using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public static class GetMyBookings
{
    /// <summary>From、To 是 Asia/Taipei 的日期，半開區間 [From, To)；都可省略，不限天數。</summary>
    public sealed record Query(int Page = 1, int PageSize = 20, DateOnly? From = null, DateOnly? To = null)
        : IQuery<PagedList<Response>>;

    // Booking 的形狀與其他 Booking 查詢一致，已取消的再加上取消資訊
    public sealed record Response(
        Guid Id,
        RoomItem Room,
        PersonItem Organizer,
        string Subject,
        int ExpectedAttendees,
        DateTimeOffset Start,
        DateTimeOffset End,
        string Status,
        CancellationItem? Cancellation);

    public sealed record RoomItem(Guid Id, string Name);

    public sealed record PersonItem(Guid Id, string DisplayName);

    public sealed record CancellationItem(PersonItem CancelledBy, DateTimeOffset CancelledAt, string? Reason);

    internal sealed class Handler(ApplicationDbContext dbContext, ICurrentEmployee currentEmployee)
        : IQueryHandler<Query, PagedList<Response>>
    {
        public async Task<Result<PagedList<Response>>> Handle(Query query, CancellationToken cancellationToken)
        {
            // 查詢沒有 ValidationDecorator，分頁參數在這裡檢查
            if (query.Page < 1)
            {
                return Result.Failure<PagedList<Response>>(Error.Problem("Bookings.InvalidPage", "page 必須大於等於 1"));
            }

            if (query.PageSize is < 1 or > 100)
            {
                return Result.Failure<PagedList<Response>>(Error.Problem("Bookings.InvalidPageSize", "pageSize 必須介於 1 到 100"));
            }

            if (query.From is not null && query.To is not null && query.From >= query.To)
            {
                return Result.Failure<PagedList<Response>>(Error.Problem("Bookings.InvalidDateRange", "from 必須早於 to"));
            }

            // 非 Employee 已在預設 policy 被擋成 403，這裡不會是 null
            CurrentEmployee employee = await currentEmployee.GetAsync(cancellationToken)
                ?? throw new InvalidOperationException("已通過 Employee 授權卻找不到 Employee");

            // 唯讀查詢：不鎖 Room、不觸發未報到釋放。依開始時間由新到舊，走 (organizer_id, lower(period)) 索引
            IQueryable<Booking> owned = dbContext.Set<Booking>()
                .Where(b => b.OrganizerId == employee.Id);

            // Period 一定是有限的 [start, end)，和 [from, to) 重疊等於 end > from 且 start < to
            if (query.From is { } from)
            {
                DateTime fromUtc = BookingRules.TaipeiMidnightUtc(from);
                owned = owned.Where(b => b.Period.UpperBound > fromUtc);
            }

            if (query.To is { } to)
            {
                DateTime toUtc = BookingRules.TaipeiMidnightUtc(to);
                owned = owned.Where(b => b.Period.LowerBound < toUtc);
            }

            IQueryable<Booking> bookings = owned
                .OrderByDescending(b => b.Period.LowerBound)
                .ThenBy(b => b.Id);

            PagedList<Booking> paged = await PagedList<Booking>.CreateAsync(
                bookings, query.Page, query.PageSize, cancellationToken);

            // 只對這一頁補上 Room 名稱與取消者名稱
            Guid[] roomIds = [.. paged.Items.Select(b => b.RoomId).Distinct()];
            Guid[] cancellerIds = [.. paged.Items.Where(b => b.CancelledBy is not null).Select(b => b.CancelledBy!.Value).Distinct()];
            Dictionary<Guid, string> rooms = await dbContext.Set<Room>()
                .Where(r => roomIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
            Dictionary<Guid, string> cancellers = await dbContext.Set<Employee>()
                .Where(e => cancellerIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.DisplayName, cancellationToken);

            return new PagedList<Response>
            {
                Items = [.. paged.Items.Select(b => ToResponse(b, employee, rooms, cancellers))],
                Page = paged.Page,
                PageSize = paged.PageSize,
                TotalCount = paged.TotalCount
            };
        }

        private static Response ToResponse(
            Booking b,
            CurrentEmployee organizer,
            Dictionary<Guid, string> rooms,
            Dictionary<Guid, string> cancellers)
        {
            CancellationItem? cancellation = b.Status == BookingStatus.Cancelled && b.CancelledBy is { } by
                ? new CancellationItem(new PersonItem(by, cancellers[by]), new DateTimeOffset(b.CancelledAt!.Value, TimeSpan.Zero), b.CancelReason)
                : null;

            return new Response(
                b.Id,
                new RoomItem(b.RoomId, rooms[b.RoomId]),
                new PersonItem(organizer.Id, organizer.DisplayName),
                b.Subject,
                b.ExpectedAttendees,
                new DateTimeOffset(b.Period.LowerBound, TimeSpan.Zero),
                new DateTimeOffset(b.Period.UpperBound, TimeSpan.Zero),
                b.Status.ToText(),
                cancellation);
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            // bookings/mine 是靜態片段，日後加 bookings/{id} 時不會被吃掉
            app.MapGet("bookings/mine", async (
                IQueryHandler<Query, PagedList<Response>> handler,
                CancellationToken cancellationToken,
                int page = 1,
                int pageSize = 20,
                DateOnly? from = null,
                DateOnly? to = null) =>
            {
                Result<PagedList<Response>> result = await handler.Handle(new Query(page, pageSize, from, to), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            .Produces<PagedList<Response>>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
