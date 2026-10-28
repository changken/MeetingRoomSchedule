using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>
/// 未報到釋放（ADR 0003）：把已過報到截止點、仍是 Confirmed 的 Booking 改成 Released。
/// 建立／改期在交易內只釋放該 Room；背景排程不帶 roomId 釋放全部。
/// </summary>
public interface INoShowReleaser
{
    /// <summary>回傳被釋放的筆數。roomId 為 null 表示所有 Room。</summary>
    Task<int> ReleaseOverdueAsync(Guid? roomId = null, CancellationToken cancellationToken = default);
}

internal sealed class NoShowReleaser(ApplicationDbContext dbContext, IDateTimeProvider dateTimeProvider)
    : INoShowReleaser
{
    /// <summary>報到截止點：開始後 15 分鐘（與報到、取消共用同一個截止點）。</summary>
    private static readonly TimeSpan CheckInDeadline = TimeSpan.FromMinutes(15);

    public async Task<int> ReleaseOverdueAsync(Guid? roomId = null, CancellationToken cancellationToken = default)
    {
        DateTime now = dateTimeProvider.UtcNow;

        // 條件式 UPDATE：只有 status = 'confirmed' 才會被改，不會蓋掉同時發生的報到或取消。
        // 透過 dbContext 執行，呼叫端若已開啟交易就會自動加入該交易。
        // 截止點 = lower(period) + 15 分鐘，now >= 截止點才釋放。
        return await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE meeting.bookings
            SET status = 'released', released_at = {now}
            WHERE status = 'confirmed'
              AND lower(period) + {CheckInDeadline} <= {now}
              AND ({roomId}::uuid IS NULL OR room_id = {roomId}::uuid)
            """, cancellationToken);
    }
}
