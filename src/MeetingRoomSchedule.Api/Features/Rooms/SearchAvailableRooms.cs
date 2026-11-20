using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using NpgsqlTypes;

namespace MeetingRoomSchedule.Api.Features.Rooms;

/// <summary>Room Search：依 Period、人數與 Equipment 找 Available 的 Room。唯讀，不鎖 Room、不做釋放（ADR 0003）。</summary>
public static class SearchAvailableRooms
{
    public sealed record Query(DateTimeOffset Start, DateTimeOffset End, int Attendees, List<string> Equipment)
        : IQuery<List<Response>>;

    public sealed record Response(Guid Id, string Name, int Capacity, List<RoomEquipmentItem> Equipments);

    internal sealed class Validator : AbstractValidator<Query>
    {
        public Validator(IDateTimeProvider dateTimeProvider)
        {
            Include(new PeriodValidator<Query>(dateTimeProvider, q => q.Start, q => q.End));

            RuleFor(q => q.Attendees).GreaterThan(0).WithMessage("人數必須大於 0");
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, List<Response>>
    {
        public async Task<Result<List<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            // Period 一律是半開區間 [start, end)
            var period = new NpgsqlRange<DateTime>(query.Start.UtcDateTime, true, query.End.UtcDateTime, false);
            List<string> codes = [.. query.Equipment.Distinct()];

            return await dbContext.Set<Room>()
                .Where(r => r.IsActive && r.Capacity >= query.Attendees)
                // 具備所有指定的 Equipment 代碼
                .Where(r => dbContext.Set<RoomEquipment>()
                    .Where(re => re.RoomId == r.Id)
                    .Join(dbContext.Equipment, re => re.EquipmentId, e => e.Id, (re, e) => e.Code)
                    .Count(code => codes.Contains(code)) == codes.Count)
                // 整段 Period 內沒有重疊的 Active Booking
                .Where(r => !dbContext.Set<Booking>().Any(b =>
                    b.RoomId == r.Id
                    && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn)
                    && b.Period.Overlaps(period)))
                .OrderBy(r => r.Capacity)
                .ThenBy(r => r.Name)
                .Select(r => new Response(r.Id, r.Name, r.Capacity,
                    dbContext.Set<RoomEquipment>()
                        .Where(re => re.RoomId == r.Id)
                        .Join(dbContext.Equipment, re => re.EquipmentId, e => e.Id, (re, e) => e)
                        .OrderBy(e => e.Code)
                        .Select(e => new RoomEquipmentItem(e.Code, e.Name))
                        .ToList()))
                .ToListAsync(cancellationToken);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("rooms/available", async (
                DateTimeOffset start,
                DateTimeOffset end,
                int attendees,
                [FromQuery] string[]? equipment,
                IQueryHandler<Query, List<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                Result<List<Response>> result = await handler.Handle(
                    new Query(start, end, attendees, [.. equipment ?? []]), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Rooms")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<List<Response>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
