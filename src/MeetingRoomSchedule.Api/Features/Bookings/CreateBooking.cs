using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using Npgsql;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class CreateBooking
{
    public sealed record Command(
        Guid RoomId,
        DateTimeOffset Start,
        DateTimeOffset End,
        string Subject,
        int ExpectedAttendees) : ICommand<Response>;

    public sealed record Response(
        Guid Id,
        ResponseRoom Room,
        ResponseOrganizer Organizer,
        string Subject,
        int ExpectedAttendees,
        DateTimeOffset Start,
        DateTimeOffset End,
        string Status);

    public sealed record ResponseRoom(Guid Id, string Name);

    public sealed record ResponseOrganizer(Guid Id, string DisplayName);

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator(IDateTimeProvider dateTimeProvider)
        {
            // 時間規則與必填欄位在進入交易前驗證（Period 規則集中在 PeriodValidator）
            Include(new PeriodValidator<Command>(dateTimeProvider, c => c.Start, c => c.End));
            RuleFor(c => c.Subject).NotEmpty().WithMessage("主題不可空白");
            RuleFor(c => c.ExpectedAttendees).GreaterThan(0);
        }
    }

    internal sealed class Handler(
        ApplicationDbContext dbContext,
        ICurrentEmployee currentEmployee,
        INoShowReleaser noShowReleaser,
        IDateTimeProvider dateTimeProvider) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            // 非 Employee 已在預設 policy 被擋成 403，這裡不會是 null
            CurrentEmployee organizer = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // (#25 冪等檢查接在這裡：同一個交易、鎖 Room 之前)

            // 1. FOR SHARE 鎖住 Room（ADR 0003）：和停用／調整容量的 FOR UPDATE 互相排隊。
            //    FOR SHARE 不能再被 LINQ 包成子查詢，所以先 ToListAsync 再取單筆。
            List<Room> rooms = await dbContext.Set<Room>()
                .FromSql($"SELECT * FROM meeting.rooms WHERE id = {command.RoomId} FOR SHARE")
                .ToListAsync(cancellationToken);

            Room? room = rooms.SingleOrDefault();
            if (room is null)
            {
                return Result.Failure<Response>(RoomErrors.NotFound(command.RoomId));
            }

            if (!room.IsActive)
            {
                return Result.Failure<Response>(BookingErrors.RoomDeactivated());
            }

            if (command.ExpectedAttendees > room.Capacity)
            {
                return Result.Failure<Response>(
                    BookingErrors.AttendeesExceedCapacity(command.ExpectedAttendees, room.Capacity));
            }

            // 2. 寫入前先釋放這間 Room 已逾時沒報到的 Booking（同一個交易，ADR 0003）
            await noShowReleaser.ReleaseOverdueAsync(room.Id, cancellationToken);

            // 3. 寫入。重疊只靠 DB 的 exclusion constraint；(#24 在此捕捉 23P01 並回 409)
            var booking = new Booking(
                Guid.NewGuid(),
                room.Id,
                organizer.Id,
                command.Subject.Trim(),
                command.ExpectedAttendees,
                command.Start.UtcDateTime,
                command.End.UtcDateTime,
                dateTimeProvider.UtcNow);
            dbContext.Set<Booking>().Add(booking);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
            {
                // 23P01：同一間 Room 的 Active Booking 時段重疊（ADR 0001）。交易已失敗，先回滾，
                // 再用乾淨的 change tracker 查出搶到該時段的 Booking，一併回給呼叫端。
                await transaction.RollbackAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();

                ConflictingBooking? conflicting = await dbContext.Set<Booking>()
                    .AsNoTracking()
                    .Where(b => b.RoomId == room.Id
                        && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                        && b.Period.Overlaps(booking.Period))
                    .Join(
                        dbContext.Set<Employee>(),
                        b => b.OrganizerId,
                        e => e.Id,
                        (b, e) => new ConflictingBooking(
                            b.Id,
                            b.Period.LowerBound,
                            b.Period.UpperBound,
                            b.Subject,
                            new ConflictingOrganizer(e.Id, e.DisplayName)))
                    .FirstOrDefaultAsync(cancellationToken);

                return Result.Failure<Response>(BookingErrors.Overlap(conflicting));
            }

            // 回應只靠 Booking 本身與其關聯資料組出，之後冪等重放才能從 DB 重建（ADR 0005）
            return new Response(
                booking.Id,
                new ResponseRoom(room.Id, room.Name),
                new ResponseOrganizer(organizer.Id, organizer.DisplayName),
                booking.Subject,
                booking.ExpectedAttendees,
                command.Start,
                command.End,
                booking.Status.ToString());
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(
            Guid RoomId,
            DateTimeOffset Start,
            DateTimeOffset End,
            string Subject,
            int ExpectedAttendees);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            // 這個端點不套用模板的 IdempotencyFilter／WithIdempotency()，冪等存在 DB（ADR 0005，#25）
            app.MapPost("bookings", async (
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                var command = new Command(
                    request.RoomId, request.Start, request.End, request.Subject, request.ExpectedAttendees);

                Result<Response> result = await handler.Handle(command, cancellationToken);

                return result.Match(
                    response => Results.Created($"/bookings/{response.Id}", response),
                    CustomResults.Problem);
            })
            .WithTags("Bookings")
            .RequireAuthorization();
        }
    }
}
