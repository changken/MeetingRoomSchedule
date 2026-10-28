using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class CreateRoom
{
    public sealed record Command(string Name, int Capacity) : ICommand<Response>;

    public sealed record Response(Guid Id);

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Name).NotEmpty();
            RuleFor(c => c.Capacity).GreaterThan(0);
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext, IDateTimeProvider dateTimeProvider)
        : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            var room = new Room(Guid.NewGuid(), command.Name.Trim(), command.Capacity, dateTimeProvider.UtcNow);

            dbContext.Set<Room>().Add(room);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // 名稱唯一性只靠 DB 的 unique index 保證，撞到就回 409
                return Result.Failure<Response>(RoomErrors.NameNotUnique(room.Name));
            }

            return new Response(room.Id);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(string Name, int Capacity);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("rooms", async (
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(request.Name, request.Capacity), cancellationToken);

                return result.Match(
                    response => Results.Created($"/rooms/{response.Id}", response),
                    CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
