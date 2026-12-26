using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public static class UpdateRoom
{
    public sealed record Command(Guid Id, string Name, int Capacity) : ICommand;

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Name).NotEmpty();
            RuleFor(c => c.Capacity).GreaterThan(0);
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext, IDateTimeProvider dateTimeProvider)
        : ICommandHandler<Command>
    {
        public async Task<Result> Handle(Command command, CancellationToken cancellationToken)
        {
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // Room 與 Booking 的交界規則（context-map、ADR 0003）：
            // 調整 Capacity 用 FOR UPDATE 鎖住 Room，和建立 Booking 的 FOR NO KEY UPDATE 互相排隊，
            // 讓 Booking 讀到的 Capacity 一定是交易當下的值。
            // FOR UPDATE 不能再被 LINQ 包成子查詢，所以先 ToListAsync 再取單筆。
            List<Room> rooms = await dbContext.Set<Room>()
                .FromSql($"SELECT * FROM meeting.rooms WHERE id = {command.Id} FOR UPDATE")
                .ToListAsync(cancellationToken);

            Room? room = rooms.SingleOrDefault();
            if (room is null)
            {
                return Result.Failure(RoomErrors.NotFound(command.Id));
            }

            // 調降 Capacity 不影響既有 Booking（範例 6.6），這裡刻意不檢查
            room.Update(command.Name.Trim(), command.Capacity, dateTimeProvider.UtcNow);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // 名稱唯一性只靠 DB 的 unique index 保證；改成自己原本的名稱不會觸發
                return Result.Failure(RoomErrors.NameNotUnique(room.Name));
            }

            return Result.Success();
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(string Name, int Capacity);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPut("rooms/{id:guid}", async (
                Guid id,
                Request request,
                ICommandHandler<Command> handler,
                CancellationToken cancellationToken) =>
            {
                Result result = await handler.Handle(new Command(id, request.Name, request.Capacity), cancellationToken);

                return result.Match(Results.NoContent, CustomResults.Problem);
            })
            .WithTags("Rooms")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
