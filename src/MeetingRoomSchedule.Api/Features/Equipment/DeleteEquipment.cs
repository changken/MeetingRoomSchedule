using Microsoft.EntityFrameworkCore;
using Npgsql;
using MeetingRoomSchedule.Api.Authorization;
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
            // room_equipment 的 FK 不加 cascade：還有 Room 在用就撞 FK，回 409（範例 9.5）
            int deleted;
            try
            {
                deleted = await dbContext.Equipment
                    .Where(e => e.Id == command.Id)
                    .ExecuteDeleteAsync(cancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation) // ExecuteDelete 直接拋 PostgresException
            {
                return Result.Failure(EquipmentErrors.InUse(command.Id));
            }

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
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
