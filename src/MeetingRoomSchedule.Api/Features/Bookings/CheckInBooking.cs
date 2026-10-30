using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class CheckInBooking
{
    public sealed record Command(Guid BookingId) : ICommand<Response>;

    public sealed record Response(Guid Id, string Status, DateTime CheckedInAt);

    internal sealed class Handler(
        ApplicationDbContext dbContext,
        ICurrentEmployee currentEmployee,
        IDateTimeProvider dateTimeProvider) : ICommandHandler<Command, Response>
    {
        /// <summary>報到時窗開始：開始前 10 分鐘（含）。</summary>
        private static readonly TimeSpan WindowOpensBefore = TimeSpan.FromMinutes(10);

        /// <summary>報到截止點：開始後 15 分鐘（不含），與取消、釋放共用同一個截止點。</summary>
        private static readonly TimeSpan Deadline = TimeSpan.FromMinutes(15);

        private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            // 非 Employee 已在預設 policy 被擋成 403，這裡不會是 null
            CurrentEmployee employee = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            Booking? booking = await dbContext.Set<Booking>()
                .AsNoTracking()
                .SingleOrDefaultAsync(b => b.Id == command.BookingId, cancellationToken);
            if (booking is null)
            {
                return Result.Failure<Response>(BookingErrors.NotFound(command.BookingId));
            }

            // 只有 Organizer 本人能報到（Admin 也不行）；先擋權限，不洩漏狀態
            if (booking.OrganizerId != employee.Id)
            {
                return Result.Failure<Response>(BookingErrors.NotOrganizer());
            }

            DateTime now = dateTimeProvider.UtcNow;
            DateTime start = booking.Period.LowerBound;

            // 條件式 UPDATE：只有 status = 'confirmed' 且在 [開始前 10 分鐘, 開始後 15 分鐘) 內才會改。
            // 與取消、釋放打同一筆時由 PG 列鎖序列化，後到的重新評估 WHERE 後不會命中，所以只有一方成功。
            int updated = await dbContext.Database.ExecuteSqlAsync($"""
                UPDATE meeting.bookings
                SET status = 'checked_in', checked_in_at = {now}
                WHERE id = {command.BookingId}
                  AND status = 'confirmed'
                  AND lower(period) - {WindowOpensBefore} <= {now}
                  AND {now} < lower(period) + {Deadline}
                """, cancellationToken);
            if (updated == 1)
            {
                return new Response(command.BookingId, BookingStatus.CheckedIn.ToText(), now);
            }

            // 沒命中：重新讀取目前狀態，回報拒絕原因
            BookingStatus status = await dbContext.Set<Booking>()
                .AsNoTracking()
                .Where(b => b.Id == command.BookingId)
                .Select(b => b.Status)
                .SingleAsync(cancellationToken);

            switch (status)
            {
                case BookingStatus.Released:
                    return Result.Failure<Response>(BookingErrors.AlreadyReleased());
                case BookingStatus.Cancelled:
                case BookingStatus.CheckedIn:
                    return Result.Failure<Response>(BookingErrors.NotCheckInable(status));
            }

            // 仍是 Confirmed：不是還沒到時窗，就是已超過截止點（排程尚未釋放）
            if (now < start - WindowOpensBefore)
            {
                string from = ToTaipeiClock(start - WindowOpensBefore);
                string to = ToTaipeiClock(start + Deadline);
                return Result.Failure<Response>(BookingErrors.CheckInNotOpen(from, to));
            }

            return Result.Failure<Response>(BookingErrors.CheckInWindowClosed());
        }

        private static string ToTaipeiClock(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Taipei).ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("bookings/{id:guid}/check-in", async (
                Guid id,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(id), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            .RequireAuthorization();
        }
    }
}
