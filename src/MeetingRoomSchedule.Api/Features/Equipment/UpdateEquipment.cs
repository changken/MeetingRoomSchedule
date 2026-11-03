using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Equipment;

public static class UpdateEquipment
{
    public sealed record Command(Guid Id, string Name) : ICommand<Response>;

    public sealed record Response(Guid Id, string Code, string Name);

    public sealed record Request(string Name);

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Id).NotEmpty();
            RuleFor(c => c.Name).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            Equipment? equipment = await dbContext.Equipment
                .SingleOrDefaultAsync(e => e.Id == command.Id, cancellationToken);

            if (equipment is null)
            {
                return Result.Failure<Response>(EquipmentErrors.NotFound(command.Id));
            }

            equipment.Rename(command.Name.Trim());
            await dbContext.SaveChangesAsync(cancellationToken);

            return new Response(equipment.Id, equipment.Code, equipment.Name);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPut("equipment/{id:guid}", async (
                Guid id,
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(id, request.Name), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Equipment")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
