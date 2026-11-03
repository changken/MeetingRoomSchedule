using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class SetRoomEquipment
{
    public sealed record Command(Guid RoomId, IReadOnlyList<string> Codes) : ICommand;

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            // body 沒給 codes 時不能讓 handler 撞 NRE；空陣列是合法的（清空所有 Equipment）
            RuleFor(c => c.Codes).NotNull();
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext) : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            if (!await dbContext.Set<Room>().AnyAsync(r => r.Id == command.RoomId, cancellationToken))
            {
                return Result.Failure(RoomErrors.NotFound(command.RoomId));
            }

            string[] codes = command.Codes.Distinct().ToArray();
            Dictionary<string, Guid> equipmentIds = await dbContext.Equipment
                .Where(e => codes.Contains(e.Code))
                .ToDictionaryAsync(e => e.Code, e => e.Id, cancellationToken);

            string[] missing = codes.Where(c => !equipmentIds.ContainsKey(c)).ToArray();
            if (missing.Length > 0)
            {
                return Result.Failure(RoomErrors.EquipmentCodesNotFound(missing));
            }

            // 整組取代：先刪掉舊的，再寫入新的，同一次 SaveChanges 是同一個交易
            List<RoomEquipment> existing = await dbContext.Set<RoomEquipment>()
                .Where(re => re.RoomId == command.RoomId)
                .ToListAsync(cancellationToken);
            dbContext.Set<RoomEquipment>().RemoveRange(existing);
            dbContext.Set<RoomEquipment>().AddRange(
                equipmentIds.Values.Select(id => new RoomEquipment { RoomId = command.RoomId, EquipmentId = id }));

            await dbContext.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(string[] Codes);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPut("rooms/{id:guid}/equipment", async (
                Guid id,
                Request request,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.Handle(new Command(id, request.Codes), cancellationToken);

                return result.Match(Results.NoContent, CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
