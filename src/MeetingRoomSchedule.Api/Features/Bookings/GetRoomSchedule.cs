using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using NpgsqlTypes;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class GetRoomSchedule
{
    /// <summary>From、To 是 Asia/Taipei 的日期，半開區間 [From, To)；缺少時為 null，由 handler 回 400。</summary>
    public sealed record Query(Guid RoomId, DateOnly? From, DateOnly? To) : IQuery<List<ScheduleItem>>;

    public sealed record ScheduleItem(Guid Id, SchedulePeriod Period, string Subject, ScheduleOrganizer Organizer, string Status);

    public sealed record SchedulePeriod(DateTimeOffset Start, DateTimeOffset End);

    public sealed record ScheduleOrganizer(Guid Id, string DisplayName);

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, List<ScheduleItem>>
    {
        private const int MaxRangeDays = 31;

        public async Task<Result<List<ScheduleItem>>> Handle(Query query, CancellationToken cancellationToken)
        {
            // 查詢沒有 ValidationDecorator，日期範圍在這裡檢查
            if (query.From is not { } from || query.To is not { } to)
            {
                return Result.Failure<List<ScheduleItem>>(Error.Problem("Bookings.DateRangeRequired", "from 和 to 都是必填"));
            }

            if (from >= to)
            {
                return Result.Failure<List<ScheduleItem>>(Error.Problem("Bookings.InvalidDateRange", "from 必須早於 to"));
            }

            if (to.DayNumber - from.DayNumber > MaxRangeDays)
            {
                return Result.Failure<List<ScheduleItem>>(
                    Error.Problem("Bookings.DateRangeTooLong", $"日期範圍最長 {MaxRangeDays} 天"));
            }

            bool roomExists = await dbContext.Set<Room>().AnyAsync(r => r.Id == query.RoomId, cancellationToken);
            if (!roomExists)
            {
                return Result.Failure<List<ScheduleItem>>(RoomErrors.NotFound(query.RoomId));
            }

            // Asia/Taipei 的 [from 00:00, to 00:00) 換算成 UTC
            var range = new NpgsqlRange<DateTime>(
                BookingRules.TaipeiMidnightUtc(from), true, BookingRules.TaipeiMidnightUtc(to), false);

            // 唯讀查詢：不鎖 Room、不釋放逾時的 Booking，容許最多約 1 分鐘的延遲（ADR 0003）
            // 刻意不分頁：只查一間 Room 的 Active Booking，exclusion constraint 保證不重疊，
            // 範圍又有上限，資料量有界；週檢視要一次畫完整週，日期範圍就是分頁單位
            var rows = await dbContext.Set<Booking>()
                .Where(b => b.RoomId == query.RoomId
                    && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                    && b.Period.Overlaps(range))
                .OrderBy(b => b.Period.LowerBound)
                .Join(dbContext.Set<Employee>(), b => b.OrganizerId, e => e.Id, (b, e) => new
                {
                    b.Id,
                    b.Period,
                    b.Subject,
                    b.Status,
                    OrganizerId = e.Id,
                    e.DisplayName
                })
                .ToListAsync(cancellationToken);

            return rows
                .Select(r => new ScheduleItem(
                    r.Id,
                    new SchedulePeriod(
                        new DateTimeOffset(r.Period.LowerBound, TimeSpan.Zero),
                        new DateTimeOffset(r.Period.UpperBound, TimeSpan.Zero)),
                    r.Subject,
                    new ScheduleOrganizer(r.OrganizerId, r.DisplayName),
                    r.Status.ToText()))
                .ToList();
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("rooms/{id:guid}/schedule", async (
                Guid id,
                // 宣告成 nullable 讓缺參數走到 handler 回 400；[Required] 讓 OpenAPI 仍標示必填
                [Required] DateOnly? from,
                [Required] DateOnly? to,
                IQueryHandler<Query, List<ScheduleItem>> handler,
                CancellationToken cancellationToken) =>
            {
                Result<List<ScheduleItem>> result = await handler.Handle(new Query(id, from, to), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<List<ScheduleItem>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
