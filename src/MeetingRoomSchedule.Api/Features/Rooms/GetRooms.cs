using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class GetRooms
{
    public sealed record Query : IQuery<List<Response>>;

    // 每間 Room 的形狀與 GET /rooms/{id} 一致
    public sealed record Response(Guid Id, string Name, int Capacity, bool IsActive, List<RoomEquipmentItem> Equipment);

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, List<Response>>
    {
        public async Task<Result<List<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            return await dbContext.Set<Room>()
                .OrderBy(r => r.Name)
                .Select(r => new Response(r.Id, r.Name, r.Capacity, r.IsActive,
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
            app.MapGet("rooms", async (
                IQueryHandler<Query, List<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                Result<List<Response>> result = await handler.Handle(new Query(), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Rooms")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<List<Response>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
