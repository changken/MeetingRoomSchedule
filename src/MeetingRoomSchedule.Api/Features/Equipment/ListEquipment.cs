using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Equipment;

public static class ListEquipment
{
    public sealed record Query : IQuery<List<Response>>;

    public sealed record Response(Guid Id, string Code, string Name);

    internal sealed class Handler(ApplicationDbContext dbContext) : IQueryHandler<Query, List<Response>>
    {
        public async Task<Result<List<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            return await dbContext.Equipment
                .AsNoTracking()
                .OrderBy(e => e.Code)
                .Select(e => new Response(e.Id, e.Code, e.Name))
                .ToListAsync(cancellationToken);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("equipment", async (
                IQueryHandler<Query, List<Response>> handler,
                CancellationToken cancellationToken) =>
            {
                Result<List<Response>> result = await handler.Handle(new Query(), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Equipment")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<List<Response>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
