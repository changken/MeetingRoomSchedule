using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>
/// 記錄未報到釋放背景排程最後一次成功執行的 UTC 時間，供健康檢查判斷排程是否停擺。
/// 啟動後尚未完成第一輪時，以建構當下的時間作為基準。
/// </summary>
public sealed class NoShowReleaseHeartbeat(IDateTimeProvider dateTimeProvider)
{
    private readonly long _startedAtUtcTicks = dateTimeProvider.UtcNow.Ticks;
    private long _lastSucceededUtcTicks = -1;

    /// <summary>最後一次成功執行的 UTC 時間；若尚未成功執行，回傳啟動時間。</summary>
    public DateTime LastActivityUtc
    {
        get
        {
            long ticks = Interlocked.Read(ref _lastSucceededUtcTicks);
            return new DateTime(ticks >= 0 ? ticks : _startedAtUtcTicks, DateTimeKind.Utc);
        }
    }

    /// <summary>記錄一次成功執行。</summary>
    public void RecordSuccess() =>
        Interlocked.Exchange(ref _lastSucceededUtcTicks, dateTimeProvider.UtcNow.Ticks);
}
