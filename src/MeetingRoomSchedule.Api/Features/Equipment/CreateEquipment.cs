using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using Npgsql;

namespace MeetingRoomSchedule.Api.Features.Equipment;

public static class CreateEquipment
{
    public sealed record Command(string Code, string Name) : ICommand<Response>;

    public sealed record Response(Guid Id, string Code, string Name);

    public sealed record Request(string Code, string Name);

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Code).NotEmpty();
            RuleFor(c => c.Name).NotEmpty();
        }
    }

    internal sealed class Handler(ApplicationDbContext dbContext) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            string code = command.Code.Trim();

            if (await dbContext.Equipment.AnyAsync(e => e.Code == code, cancellationToken))
            {
                return Result.Failure<Response>(EquipmentErrors.CodeNotUnique(code));
            }

            var equipment = new Equipment(Guid.NewGuid(), code, command.Name.Trim());
            dbContext.Equipment.Add(equipment);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // 兩個請求同時新增同一個代碼，輸的那個撞到 unique index
                return Result.Failure<Response>(EquipmentErrors.CodeNotUnique(code));
            }

            return new Response(equipment.Id, equipment.Code, equipment.Name);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("equipment", async (
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(request.Code, request.Name), cancellationToken);

                return result.Match(
                    r => Results.Created($"/equipment/{r.Id}", r),
                    CustomResults.Problem);
            })
            .WithTags("Equipment")
            .RequireAuthorization(PermissionProvider.RoomsManage);
        }
    }
}
