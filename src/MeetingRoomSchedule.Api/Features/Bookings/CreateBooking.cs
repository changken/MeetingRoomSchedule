using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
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
        int ExpectedAttendees,
        string? IdempotencyKey) : ICommand<Response>;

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
            RuleFor(c => c.IdempotencyKey).NotEmpty().WithMessage("必須帶 Idempotency-Key");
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

            // 冪等（ADR 0005）：同一個交易、鎖 Room 之前。
            // 先對 (Organizer, key) 取 transaction-level advisory lock，讓同 key 的並行請求排隊：
            // 後到的等前一個提交（或回滾）後才繼續，之後的查詢一定看得到已提交的 idempotency_keys，
            // 不會走到唯一鍵衝突（PG 交易遇到錯誤就 abort，無法在同一交易內重試）。
            string idempotencyKey = command.IdempotencyKey!;
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({organizer.Id.ToString("N") + idempotencyKey}, 0))",
                cancellationToken);

            string requestHash = ComputeRequestHash(command);
            IdempotencyKey? existing = await dbContext.Set<IdempotencyKey>()
                .SingleOrDefaultAsync(k => k.OrganizerId == organizer.Id && k.Key == idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return existing.RequestHash == requestHash
                    ? await RebuildResponseAsync(existing.BookingId, cancellationToken)
                    : Result.Failure<Response>(BookingErrors.IdempotencyKeyConflict());
            }

            // 1. FOR NO KEY UPDATE 鎖住 Room（ADR 0003）：和停用／調整容量的 FOR UPDATE 互相排隊，
            //    同一間 Room 的建立和改期也彼此排隊。兩個交易同時寫入重疊時段會在 exclusion
            //    constraint 上互等（40P01），排隊後輸家才會拿到 23P01。防重疊本身仍只靠 constraint。
            //    鎖定子句不能再被 LINQ 包成子查詢，所以先 ToListAsync 再取單筆。
            List<Room> rooms = await dbContext.Set<Room>()
                .FromSql($"SELECT * FROM meeting.rooms WHERE id = {command.RoomId} FOR NO KEY UPDATE")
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

            // 3. 寫入。重疊只靠 DB 的 exclusion constraint；下面的 catch 捕捉 23P01 並回 409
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
            // 冪等紀錄和 Booking 在同一次 SaveChanges／同一個交易寫入
            dbContext.Set<IdempotencyKey>().Add(
                new IdempotencyKey(organizer.Id, idempotencyKey, requestHash, booking.Id, dateTimeProvider.UtcNow));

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
                booking.Status.ToText());
        }

        // 請求內容雜湊：用正規化後的欄位（UTC、去頭尾空白的 Subject），不含 key 本身
        private static string ComputeRequestHash(Command c)
        {
            string canonical = string.Join(
                '|',
                c.RoomId,
                c.Start.UtcDateTime.Ticks,
                c.End.UtcDateTime.Ticks,
                c.Subject.Trim(),
                c.ExpectedAttendees);
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }

        // 重試時從 DB 重建回應（ADR 0005），狀態碼由 Endpoint 一律回 201（同原始回應）
        private async Task<Result<Response>> RebuildResponseAsync(Guid bookingId, CancellationToken cancellationToken)
        {
            Booking booking = await dbContext.Set<Booking>().SingleAsync(b => b.Id == bookingId, cancellationToken);
            Room room = await dbContext.Set<Room>().SingleAsync(r => r.Id == booking.RoomId, cancellationToken);
            Employee organizer = await dbContext.Set<Employee>()
                .SingleAsync(e => e.Id == booking.OrganizerId, cancellationToken);

            return new Response(
                booking.Id,
                new ResponseRoom(room.Id, room.Name),
                new ResponseOrganizer(organizer.Id, organizer.DisplayName),
                booking.Subject,
                booking.ExpectedAttendees,
                new DateTimeOffset(booking.Period.LowerBound, TimeSpan.Zero),
                new DateTimeOffset(booking.Period.UpperBound, TimeSpan.Zero),
                booking.Status.ToText());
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
                [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                var command = new Command(
                    request.RoomId, request.Start, request.End, request.Subject, request.ExpectedAttendees,
                    idempotencyKey);

                Result<Response> result = await handler.Handle(command, cancellationToken);

                return result.Match(
                    response => Results.Created($"/bookings/{response.Id}", response),
                    CustomResults.Problem);
            })
            .WithTags("Bookings")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<Response>(StatusCodes.Status201Created)
            .RequireAuthorization();
        }
    }
}
