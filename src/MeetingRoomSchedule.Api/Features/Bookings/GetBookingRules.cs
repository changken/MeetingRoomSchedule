using System.Globalization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;

namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>規則參數端點：唯讀，只暴露現有規則的值，前端不用寫死。</summary>
public static class GetBookingRules
{
    public sealed record Query : IQuery<Response>;

    /// <summary>openDays：0 = 星期日、1 = 星期一，與 JavaScript 的 getDay() 相同。</summary>
    public sealed record Response(
        int SlotMinutes,
        int MinDurationMinutes,
        int MaxDurationMinutes,
        int BookingHorizonDays,
        string OpeningTime,
        string ClosingTime,
        string TimeZone,
        int[] OpenDays,
        int CheckInOpensBeforeMinutes,
        int CheckInDeadlineMinutes);

    internal sealed class Handler : IQueryHandler<Query, Response>
    {
        public Task<Result<Response>> Handle(Query query, CancellationToken cancellationToken)
        {
            // 參數型別 object 只是為了取用泛型類別上的常數，與驗證的對象無關
            var response = new Response(
                PeriodValidator<object>.SlotMinutes,
                (int)PeriodValidator<object>.MinDuration.TotalMinutes,
                (int)PeriodValidator<object>.MaxDuration.TotalMinutes,
                (int)PeriodValidator<object>.BookingHorizon.TotalDays,
                PeriodValidator<object>.OpeningTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                PeriodValidator<object>.ClosingTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
                BookingRules.TaipeiTimeZone.Id,
                PeriodValidator<object>.OpenDays.Select(d => (int)d).ToArray(),
                (int)BookingRules.CheckInOpensBefore.TotalMinutes,
                (int)BookingRules.CheckInDeadline.TotalMinutes);

            return Task.FromResult(Result.Success(response));
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapGet("booking-rules", async (
                IQueryHandler<Query, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Query(), cancellationToken);

                return result.Match(Results.Ok, CustomResults.Problem);
            })
            .WithTags("Bookings")
            // 宣告回應結構，前端的 API 型別才拿得到欄位
            .Produces<Response>(StatusCodes.Status200OK)
            .RequireAuthorization();
        }
    }
}
