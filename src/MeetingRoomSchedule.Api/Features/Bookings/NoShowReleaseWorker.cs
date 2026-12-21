namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>
/// 背景排程：每分鐘對所有 Room 執行一次未報到釋放（ADR 0003）。
/// 每次執行使用自己的 DI scope；單次失敗只記錄錯誤，下一分鐘照常執行。
/// 設定 NoShowRelease:Enabled=false 可停用（整合測試使用）。
/// </summary>
public sealed class NoShowReleaseWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<NoShowReleaseWorker> logger,
    bool enabled = true,
    NoShowReleaseHeartbeat? heartbeat = null)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // 應用程式關閉，正常結束
        }
    }

    /// <summary>執行一次釋放；例外只記 log，不往外拋。</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            INoShowReleaser releaser = scope.ServiceProvider.GetRequiredService<INoShowReleaser>();

            int released = await releaser.ReleaseOverdueAsync(null, cancellationToken);
            heartbeat?.RecordSuccess();
            if (released > 0)
            {
                logger.LogInformation("未報到釋放：釋放 {Count} 筆 Booking", released);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "未報到釋放執行失敗，下一分鐘重試");
        }
    }
}
