using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Authentication;

public sealed record CurrentEmployee(Guid Id, string Email, string DisplayName, EmployeeRole Role);

/// <summary>
/// 目前呼叫者對應的 Employee；handler 只依賴這個，不直接讀 claims。
/// 找不到（不是 Employee）時回傳 null。
/// </summary>
public interface ICurrentEmployee
{
    Task<CurrentEmployee?> GetAsync(CancellationToken cancellationToken);
}
