using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class RescheduleBooking
{
    public sealed record Command(
        Guid BookingId,
        Guid RoomId,
        DateTimeOffset Start,
        DateTimeOffset End,
        int? ExpectedAttendees) : ICommand<Response>;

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
            // 新 Period 套用與建立 Booking 相同的共用規則
            Include(new PeriodValidator<Command>(dateTimeProvider, c => c.Start, c => c.End));
            RuleFor(c => c.ExpectedAttendees).GreaterThan(0).When(c => c.ExpectedAttendees is not null);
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
            CurrentEmployee caller = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            Booking? existing = await dbContext.Set<Booking>()
                .AsNoTracking()
                .SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            if (existing is null)
            {
                return Result.Failure<Response>(BookingErrors.NotFound(command.BookingId));
            }

            // 只有 Organizer 本人可以改期，Admin 也不行
            if (existing.OrganizerId != caller.Id)
            {
                return Result.Failure<Response>(BookingErrors.NotOrganizer());
            }

            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // 1. FOR NO KEY UPDATE 鎖住目標 Room 和原本的 Room（ADR 0003），理由同建立 Booking。
            //    原本的 Room 也要鎖，兩筆預約互換 Room 時才不會互等；依 id 順序鎖，避免鎖之間互等
            List<Room> rooms = await dbContext.Set<Room>()
                .FromSql($"SELECT * FROM meeting.rooms WHERE id IN ({command.RoomId}, {existing.RoomId}) ORDER BY id FOR NO KEY UPDATE")
                .ToListAsync(cancellationToken);

            Room? room = rooms.SingleOrDefault(r => r.Id == command.RoomId);
            if (room is null)
            {
                return Result.Failure<Response>(RoomErrors.NotFound(command.RoomId));
            }

            if (!room.IsActive)
            {
                return Result.Failure<Response>(BookingErrors.RoomDeactivated());
            }

            // 沒指定人數就沿用原本的；即使只改時間，也要用目標 Room 現在的容量檢查
            int attendees = command.ExpectedAttendees ?? existing.ExpectedAttendees;
            if (attendees > room.Capacity)
            {
                return Result.Failure<Response>(BookingErrors.AttendeesExceedCapacity(attendees, room.Capacity));
            }

            // 2. 寫入前先釋放目標 Room 已逾時沒報到的 Booking（同一個交易）
            await noShowReleaser.ReleaseOverdueAsync(room.Id, cancellationToken);

            // 3. 條件式 UPDATE：同一列、同一個 Id；只有還是 confirmed 且尚未開始才會成功。
            //    跟自己原本重疊的時段不會撞 exclusion constraint（更新的是同一列）。
            DateTime now = dateTimeProvider.UtcNow;
            DateTime start = command.Start.UtcDateTime;
            DateTime end = command.End.UtcDateTime;
            int updated;
            try
            {
                updated = await dbContext.Database.ExecuteSqlAsync($"""
                    UPDATE meeting.bookings
                    SET room_id = {room.Id},
                        period = tstzrange({start}, {end}, '[)'),
                        expected_attendees = {attendees}
                    WHERE id = {command.BookingId}
                      AND status = 'confirmed'
                      AND lower(period) > {now}
                    """, cancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ExclusionViolation)
            {
                // 23P01：目標時段與他人的 Active Booking 重疊（ADR 0001）。交易已失敗，先回滾
                // （原 Booking 維持原樣），再查出衝突的 Booking 一併回給呼叫端。
                await transaction.RollbackAsync(cancellationToken);

                ConflictingBooking? conflicting = await dbContext.Set<Booking>()
                    .AsNoTracking()
                    .Where(b => b.RoomId == room.Id
                        && b.Id != command.BookingId
                        && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                        && b.Period.Overlaps(new NpgsqlRange<DateTime>(start, true, end, false)))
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

            if (updated == 0)
            {
                // 更新 0 筆：已過報到截止、仍是 confirmed、排程還沒釋放的 Booking，
                // 改期只釋放了目標 Room，這裡補釋放它原本所在的 Room，結果是 Released 而不是「已經開始」
                // （跟取消的範例 5.6 一致）
                Booking? current = await dbContext.Set<Booking>()
                    .AsNoTracking()
                    .SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
                if (current is { Status: BookingStatus.Confirmed }
                    && now >= current.Period.LowerBound + BookingRules.CheckInDeadline)
                {
                    await noShowReleaser.ReleaseOverdueAsync(current.RoomId, cancellationToken);
                }

                // 在同一個交易內重新查目前狀態（才看得到剛剛釋放的結果），決定回哪一種 409。
                // 這個交易裡除了釋放沒有別的寫入，所以拒絕時也要提交，釋放才不會被回滾（同取消）
                Result<Response> rejection = await DescribeRejectionAsync(command.BookingId, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return rejection;
            }

            await transaction.CommitAsync(cancellationToken);

            return new Response(
                command.BookingId,
                new ResponseRoom(room.Id, room.Name),
                new ResponseOrganizer(caller.Id, caller.DisplayName),
                existing.Subject,
                attendees,
                command.Start,
                command.End,
                BookingStatus.Confirmed.ToText());
        }

        private async Task<Result<Response>> DescribeRejectionAsync(
            Guid bookingId, CancellationToken cancellationToken)
        {
            // AsNoTracking 直接讀 DB 的最新狀態
            Booking? current = await dbContext.Set<Booking>()
                .AsNoTracking()
                .SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken);
            if (current is null)
            {
                return Result.Failure<Response>(BookingErrors.NotFound(bookingId));
            }

            return current.Status switch
            {
                BookingStatus.CheckedIn => Result.Failure<Response>(BookingErrors.CannotRescheduleCheckedIn()),
                BookingStatus.Confirmed => Result.Failure<Response>(BookingErrors.CannotRescheduleStarted()),
                _ => Result.Failure<Response>(BookingErrors.CannotRescheduleInactive(current.Status))
            };
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(Guid RoomId, DateTimeOffset Start, DateTimeOffset End, int? ExpectedAttendees);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            // 不需要 Idempotency-Key：條件式狀態轉換本身可安全重送（ADR 0005）
            app.MapPost("bookings/{id:guid}/reschedule", async (
                Guid id,
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                var command = new Command(id, request.RoomId, request.Start, request.End, request.ExpectedAttendees);

                Result<Response> result = await handler.Handle(command, cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            .RequireAuthorization();
        }
    }
}
