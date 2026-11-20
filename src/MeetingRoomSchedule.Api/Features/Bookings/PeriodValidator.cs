using FluentValidation;
using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>
/// Period 的集中規則（建立 Booking、改期、找空房共用）。參數寫死為常數，不做成設定。
/// 用法：在任何 Validator 內 <c>Include(new PeriodValidator&lt;Command&gt;(dateTimeProvider, c =&gt; c.Start, c =&gt; c.End));</c>
/// </summary>
internal sealed class PeriodValidator<T> : AbstractValidator<T>
{
    internal const int SlotMinutes = 15;
    internal static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan MaxDuration = TimeSpan.FromHours(4);
    internal static readonly TimeSpan BookingHorizon = TimeSpan.FromDays(30);
    internal static readonly TimeSpan OpeningTime = TimeSpan.FromHours(8);
    internal static readonly TimeSpan ClosingTime = TimeSpan.FromHours(20);

    /// <summary>開放的星期（週一到週五），週末不開放。</summary>
    internal static readonly DayOfWeek[] OpenDays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public PeriodValidator(
        IDateTimeProvider dateTimeProvider,
        Func<T, DateTimeOffset> startSelector,
        Func<T, DateTimeOffset> endSelector)
    {
        RuleFor(x => x).Custom((instance, context) =>
        {
            DateTimeOffset start = startSelector(instance);
            DateTimeOffset end = endSelector(instance);
            var now = new DateTimeOffset(dateTimeProvider.UtcNow, TimeSpan.Zero);

            void Fail(string message) => context.AddFailure("Period", message);

            DateTimeOffset localStart = TimeZoneInfo.ConvertTime(start, BookingRules.TaipeiTimeZone);
            DateTimeOffset localEnd = TimeZoneInfo.ConvertTime(end, BookingRules.TaipeiTimeZone);

            if (!IsOnSlot(localStart) || !IsOnSlot(localEnd))
            {
                Fail($"開始和結束時間必須對齊 {SlotMinutes} 分鐘");
            }

            TimeSpan duration = end - start;
            if (duration < MinDuration)
            {
                Fail("時段最短 15 分鐘");
            }
            else if (duration > MaxDuration)
            {
                Fail("時段最長 4 小時");
            }

            if (start <= now)
            {
                Fail("開始時間必須晚於現在");
            }

            if (start >= now + BookingHorizon)
            {
                Fail("只能預約 30 天內");
            }

            if (!OpenDays.Contains(localStart.DayOfWeek))
            {
                Fail("週末不開放");
            }
            else if (localStart.TimeOfDay < OpeningTime
                || localEnd.Date != localStart.Date
                || localEnd.TimeOfDay > ClosingTime)
            {
                Fail("超出開放時間 08:00–20:00");
            }
        });
    }

    private static bool IsOnSlot(DateTimeOffset local) =>
        local.TimeOfDay.Ticks % TimeSpan.FromMinutes(SlotMinutes).Ticks == 0;
}
