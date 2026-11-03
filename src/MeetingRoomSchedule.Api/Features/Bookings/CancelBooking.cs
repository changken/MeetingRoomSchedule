using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class CancelBooking
{
    public sealed record Command(Guid BookingId, string? Reason) : ICommand<Response>;

    public sealed record Response(
        Guid Id,
        ResponseRoom Room,
        ResponsePerson Organizer,
        string Subject,
        int ExpectedAttendees,
        DateTimeOffset Start,
        DateTimeOffset End,
        string Status,
        ResponseCancellation Cancellation);

    public sealed record ResponseRoom(Guid Id, string Name);

    public sealed record ResponsePerson(Guid Id, string DisplayName);

    public sealed record ResponseCancellation(ResponsePerson CancelledBy, DateTimeOffset CancelledAt, string? Reason);

    internal sealed class Handler(
        ApplicationDbContext dbContext,
        ICurrentEmployee currentEmployee,
        INoShowReleaser noShowReleaser,
        IDateTimeProvider dateTimeProvider) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            CurrentEmployee actor = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            // 先查 Booking 做 404／403／400 檢查；Organizer 不會變，所以不需要鎖
            Booking? booking = await dbContext.Set<Booking>().AsNoTracking()
                .SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            if (booking is null)
            {
                return Result.Failure<Response>(BookingErrors.NotFound(command.BookingId));
            }

            bool isOrganizer = booking.OrganizerId == actor.Id;
            if (!isOrganizer && actor.Role != EmployeeRole.Admin)
            {
                return Result.Failure<Response>(BookingErrors.CancelForbidden());
            }

            // Admin 代取消別人的預約，原因必填
            string? reason = string.IsNullOrWhiteSpace(command.Reason) ? null : command.Reason.Trim();
            if (!isOrganizer && reason is null)
            {
                return Result.Failure<Response>(BookingErrors.CancelReasonRequired());
            }

            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            // 1. 先執行未報到釋放（同一個交易，ADR 0003）：過了截止點的 Booking 這時會變成 Released
            await noShowReleaser.ReleaseOverdueAsync(booking.RoomId, cancellationToken);

            // 2. 條件式 UPDATE：只有 confirmed 且尚未過截止點（開始 + 15 分鐘）才取消
            DateTime now = dateTimeProvider.UtcNow;
            int updated = await dbContext.Database.ExecuteSqlAsync($"""
                UPDATE meeting.bookings
                SET status = 'cancelled', cancelled_at = {now}, cancelled_by = {actor.Id}, cancel_reason = {reason}
                WHERE id = {booking.Id}
                  AND status = 'confirmed'
                  AND {now} < lower(period) + {BookingRules.CheckInDeadline}
                """, cancellationToken);

            // 取消失敗也要提交：釋放已經發生，狀態必須保留為 Released（範例 5.6）
            // commit 刻意沿用請求的 token：斷線時回滾只會讓這次釋放延後，下次寫入或排程會再釋放（ADR 0003）
            await transaction.CommitAsync(cancellationToken);

            Booking current = await dbContext.Set<Booking>().AsNoTracking()
                .SingleAsync(b => b.Id == booking.Id, cancellationToken);
            if (updated == 0)
            {
                return Result.Failure<Response>(BookingErrors.CancelRejected(current.Status));
            }

            Room room = await dbContext.Set<Room>().AsNoTracking().SingleAsync(r => r.Id == current.RoomId, cancellationToken);
            string organizerName = isOrganizer
                ? actor.DisplayName
                : await dbContext.Set<Employee>().Where(e => e.Id == current.OrganizerId)
                    .Select(e => e.DisplayName).SingleAsync(cancellationToken);

            return new Response(
                current.Id,
                new ResponseRoom(room.Id, room.Name),
                new ResponsePerson(current.OrganizerId, organizerName),
                current.Subject,
                current.ExpectedAttendees,
                new DateTimeOffset(current.Period.LowerBound, TimeSpan.Zero),
                new DateTimeOffset(current.Period.UpperBound, TimeSpan.Zero),
                current.Status.ToText(),
                new ResponseCancellation(
                    new ResponsePerson(actor.Id, actor.DisplayName),
                    new DateTimeOffset(now, TimeSpan.Zero),
                    current.CancelReason));
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(string? Reason);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("bookings/{id:guid}/cancel", async (
                Guid id,
                [FromBody] Request? request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(id, request?.Reason), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            .RequireAuthorization();
        }
    }
}
