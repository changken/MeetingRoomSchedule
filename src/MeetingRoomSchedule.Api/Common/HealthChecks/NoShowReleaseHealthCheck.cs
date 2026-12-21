using MeetingRoomSchedule.Api.Features.Bookings;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MeetingRoomSchedule.Api.Common.HealthChecks;

/// <summary>
/// 檢查未報到釋放背景排程是否在時限內有成功執行；逾時回傳 Degraded（/health 仍回 200）。
/// </summary>
public sealed class NoShowReleaseHealthCheck(
    NoShowReleaseHeartbeat heartbeat,
    IDateTimeProvider dateTimeProvider) : IHealthCheck
{
    private static readonly TimeSpan DegradedThreshold = TimeSpan.FromMinutes(3);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        TimeSpan elapsed = dateTimeProvider.UtcNow - heartbeat.LastActivityUtc;
        return Task.FromResult(
            elapsed > DegradedThreshold
                ? HealthCheckResult.Degraded()
                : HealthCheckResult.Healthy());
    }
}
