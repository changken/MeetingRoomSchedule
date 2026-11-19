using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Features.Me;

public static class GetMe
{
    public sealed record Query : IQuery<Response>;

    public sealed record Response(Guid Id, string Email, string DisplayName, string Role);

    internal sealed class Handler(ICurrentEmployee currentEmployee) : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            // 非 Employee 已在預設 policy 被擋成 403，這裡不會是 null
            CurrentEmployee employee = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            string role = employee.Role == EmployeeRole.Admin ? "admin" : "employee";

            return new Response(employee.Id, employee.Email, employee.DisplayName, role);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("me", async (
                IQueryHandler<Query, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Query(), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Me")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<Response>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
