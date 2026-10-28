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
            CurrentEmployee? employee = await currentEmployee.GetAsync(cancellationToken);

            if (employee is null)
            {
                // 非 Employee 一律回 403 由後續 ticket（#13）以 authorization requirement 處理
                return Result.Failure<Response>(Error.NotFound("Employees.NotFound", "找不到對應的 Employee"));
            }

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
            .RequireAuthorization();
        }
    }
}
