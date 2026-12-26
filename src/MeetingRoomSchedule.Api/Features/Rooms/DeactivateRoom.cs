using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NpgsqlTypes;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class DeactivateRoom
{
    public sealed record Command(Guid Id) : ICommand;

    internal sealed class Handler(
        ApplicationDbContext dbContext,
        INoShowReleaser noShowReleaser,
        IDateTimeProvider dateTimeProvider) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // 停用前要問 Booking（context-map、ADR 0003）：用 FOR UPDATE 鎖住 Room，
            // 和建立 Booking 的 FOR NO KEY UPDATE 互相排隊，兩邊同時發生只會有一邊成功。
            // FOR UPDATE 不能再被 LINQ 包成子查詢，所以先 ToListAsync 再取單筆。
            List<Room> rooms = await dbContext.Set<Room>()
                .FromSql($"SELECT * FROM meeting.rooms WHERE id = {command.Id} FOR UPDATE")
                .ToListAsync(cancellationToken);

            if (rooms.SingleOrDefault() is null)
            {
                return Result.Failure(RoomErrors.NotFound(command.Id));
            }

            DateTime now = dateTimeProvider.UtcNow;

            // 先釋放這間 Room 已逾時沒報到的 Booking（同一個交易，ADR 0003），
            // 免得已經等同釋放、只是排程還沒掃到的 Booking 擋住停用
            await noShowReleaser.ReleaseOverdueAsync(command.Id, cancellationToken);

            // [now, ∞) 與 Period 有重疊 ⇔ 結束時間晚於現在（Period 是半開區間，剛好在現在結束的不算）
            var stillRunningOrFuture = new NpgsqlRange<DateTime>(now, true, false, default, false, true);

            // 其餘只讀不寫 bookings：結束時間晚於現在的 Active Booking（未來或進行中）會阻擋停用
            List<ConflictingBooking> blocking = await dbContext.Set<Booking>()
                .AsNoTracking()
                .Where(b => b.RoomId == command.Id
                    && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                    && b.Period.Overlaps(stillRunningOrFuture))
                .Join(
                    dbContext.Set<Employee>(),
                    b => b.OrganizerId,
                    e => e.Id,
                    (b, e) => new { Booking = b, Organizer = e })
                // 排序要在投影成 ConflictingBooking 之前，EF 才翻得成 SQL
                .OrderBy(x => x.Booking.Period.LowerBound)
                .Select(x => new ConflictingBooking(
                    x.Booking.Id,
                    x.Booking.Period.LowerBound,
                    x.Booking.Period.UpperBound,
                    x.Booking.Subject,
                    new ConflictingOrganizer(x.Organizer.Id, x.Organizer.DisplayName)))
                .ToListAsync(cancellationToken);

            if (blocking.Count > 0)
            {
                return Result.Failure(DeactivateRoomErrors.HasActiveBookings(blocking));
            }

            // 已停用時不改動任何欄位，狀態維持不變
            await dbContext.Database.ExecuteSqlAsync(
                $"UPDATE meeting.rooms SET is_active = false, updated_at = {now} WHERE id = {command.Id} AND is_active",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Result.Success();
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("rooms/{id:guid}/deactivate", async (
                Guid id,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.Handle(new Command(id), cancellationToken);

                return result.Match(Results.NoContent, CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}

public static class DeactivateRoomErrors
{
    /// <summary>409：Room 還有未來或進行中的 Active Booking，列出 Period、Subject、Organizer 讓 Admin 先處理。</summary>
    public static Error HasActiveBookings(IReadOnlyList<ConflictingBooking> blocking) => new ConflictError(
        "Rooms.HasActiveBookings",
        "Room 還有未來或進行中的預約，請先處理後再停用",
        "blockingBookings",
        blocking);
}
