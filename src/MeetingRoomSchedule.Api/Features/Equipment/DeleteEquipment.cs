using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Equipment;

public static class DeleteEquipment
{
    public sealed record Command(Guid Id) : ICommand;

    internal sealed class Handler(ApplicationDbContext dbContext) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            // 還沒有 room_equipment，所以一定刪得掉；「Room 還在用」的 409 在 Room 的 Equipment 那張補上（範例 9.5）
            int deleted = await dbContext.Equipment
                .Where(e => e.Id == command.Id)
                .ExecuteDeleteAsync(cancellationToken);

            return deleted == 0
                ? Result.Failure(EquipmentErrors.NotFound(command.Id))
                : Result.Success();
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapDelete("equipment/{id:guid}", async (
                Guid id,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.Handle(new Command(id), cancellationToken);

                return result.Match(Results.NoContent, CustomResults.Problem);
            })
            .WithTags("Equipment")
            .RequireAuthorization("rooms:manage");
        }
    }
}
