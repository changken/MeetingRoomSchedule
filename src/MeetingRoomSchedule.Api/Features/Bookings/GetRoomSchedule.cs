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
    public sealed record Query(Guid RoomId, DateOnly Date) : IQuery<List<ScheduleItem>>;

    public sealed record ScheduleItem(Guid Id, SchedulePeriod Period, string Subject, ScheduleOrganizer Organizer, string Status);

    public sealed record SchedulePeriod(DateTimeOffset Start, DateTimeOffset End);

    public sealed record ScheduleOrganizer(Guid Id, string DisplayName);

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, List<ScheduleItem>>
    {
        public async Task<Result<List<ScheduleItem>>> Handle(Query query, CancellationToken cancellationToken)
        {
            bool roomExists = await dbContext.Set<Room>().AnyAsync(r => r.Id == query.RoomId, cancellationToken);
            if (!roomExists)
            {
                return Result.Failure<List<ScheduleItem>>(RoomErrors.NotFound(query.RoomId));
            }

            // Asia/Taipei 當天的 [00:00, 隔天 00:00) 換算成 UTC
            DateTime dayStart = TimeZoneInfo.ConvertTimeToUtc(query.Date.ToDateTime(TimeOnly.MinValue), BookingRules.TaipeiTimeZone);
            DateTime dayEnd = TimeZoneInfo.ConvertTimeToUtc(query.Date.AddDays(1).ToDateTime(TimeOnly.MinValue), BookingRules.TaipeiTimeZone);
            var day = new NpgsqlRange<DateTime>(dayStart, true, dayEnd, false);

            // 唯讀查詢：不鎖 Room、不釋放逾時的 Booking，容許最多約 1 分鐘的延遲（ADR 0003）
            var rows = await dbContext.Set<Booking>()
                .Where(b => b.RoomId == query.RoomId
                    && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                    && b.Period.Overlaps(day))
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
                DateOnly date,
                IQueryHandler<Query, List<ScheduleItem>> handler,
                CancellationToken cancellationToken) =>
            {
                Result<List<ScheduleItem>> result = await handler.Handle(new Query(id, date), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<List<ScheduleItem>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
