using MeetingRoomSchedule.Api.Common;

namespace IntegrationTests.Clock;

// 整合測試用的假時鐘：測試可設定任意 UTC 時間
public sealed class FakeDateTimeProvider : IDateTimeProvider
{
    public static readonly DateTime DefaultUtcNow = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public DateTime UtcNow { get; private set; } = DefaultUtcNow;

    public void SetUtcNow(DateTime utcNow) => UtcNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

    public void Reset() => UtcNow = DefaultUtcNow;
}
