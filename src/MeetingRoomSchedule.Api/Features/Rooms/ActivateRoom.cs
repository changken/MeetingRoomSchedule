using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class ActivateRoom
{
    public sealed record Command(Guid Id) : ICommand;

    internal sealed class Handler(ApplicationDbContext dbContext, IDateTimeProvider dateTimeProvider)
        : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            DateTime now = dateTimeProvider.UtcNow;

            // 條件式 UPDATE：只有停用中的 Room 會被改到；單一語句本身就是原子的，
            // 與停用的 FOR UPDATE 會互相排隊，不需要另外開交易
            int updated = await dbContext.Set<Room>()
                .Where(r => r.Id == command.Id && !r.IsActive)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(r => r.IsActive, true).SetProperty(r => r.UpdatedAt, now),
                    cancellationToken);

            if (updated > 0)
            {
                return Result.Success();
            }

            // 沒更新到：Room 不存在回 404；已經啟用則視為成功、狀態不變（冪等）
            bool exists = await dbContext.Set<Room>().AnyAsync(r => r.Id == command.Id, cancellationToken);

            return exists ? Result.Success() : Result.Failure(RoomErrors.NotFound(command.Id));
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("rooms/{id:guid}/activate", async (
                Guid id,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.Handle(new Command(id), cancellationToken);

                return result.Match(Results.NoContent, CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
