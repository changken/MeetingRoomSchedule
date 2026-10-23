using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Users;

public static class GetUserById
{
    public sealed record Query(Guid UserId) : IQuery<Response>;

    public sealed record Response
    {
        public Guid Id { get; init; }

        public string Email { get; init; }

        public string FirstName { get; init; }

        public string LastName { get; init; }
    }

    internal sealed class Handler(ApplicationDbContext context, IUserContext userContext)
        : IQueryHandler<Query, Response>
    {
        public async Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            if (query.UserId != userContext.UserId)
            {
                return Result.Failure<Response>(UserErrors.Unauthorized());
            }

            Response? user = await context.Users
                .Where(u => u.Id == query.UserId)
                .Select(u => new Response
                {
                    Id = u.Id,
                    FirstName = u.FirstName,
                    LastName = u.LastName,
                    Email = u.Email
                })
                .SingleOrDefaultAsync(cancellationToken);

            if (user is null)
            {
                return Result.Failure<Response>(UserErrors.NotFound(query.UserId));
            }

            return user;
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("users/{userId}", async (
                Guid userId,
                IQueryHandler<Query, Response> handler,
                CancellationToken cancellationToken) =>
            {
                var query = new Query(userId);

                Result<Response> result = await handler.Handle(query, cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .HasPermission(Permissions.UsersAccess)
            .WithTags(Tags.Users);
        }
    }
}
