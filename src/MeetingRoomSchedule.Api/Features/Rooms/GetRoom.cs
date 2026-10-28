using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class GetRoom
{
    public sealed record Query(Guid Id) : IQuery<Response>;

    public sealed record Response(Guid Id, string Name, int Capacity, bool IsActive, List<RoomEquipmentItem> Equipment);

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            Response? room = await dbContext.Set<Room>()
                .Where(r => r.Id == query.Id)
                .Select(r => new Response(r.Id, r.Name, r.Capacity, r.IsActive,
                    dbContext.Set<RoomEquipment>()
                        .Where(re => re.RoomId == r.Id)
                        .Join(dbContext.Equipment, re => re.EquipmentId, e => e.Id, (re, e) => e)
                        .OrderBy(e => e.Code)
                        .Select(e => new RoomEquipmentItem(e.Code, e.Name))
                        .ToList()))
                .SingleOrDefaultAsync(cancellationToken);

            return room is null ? Result.Failure<Response>(RoomErrors.NotFound(query.Id)) : room;
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("rooms/{id:guid}", async (
                Guid id,
                IQueryHandler<Query, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Query(id), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization();
        }
    }
}
