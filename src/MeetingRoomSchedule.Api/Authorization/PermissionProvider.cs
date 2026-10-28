using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Authorization;

internal sealed class PermissionProvider(ICurrentEmployee currentEmployee)
{
    public const string RoomsManage = "rooms:manage";

    /// <summary>權限來自 employees.role；admin 才有 rooms:manage，其他 permission 之後的 spec 需要時再加。</summary>
    public async Task<HashSet<string>> GetForCurrentEmployeeAsync(CancellationToken cancellationToken)
    {
        CurrentEmployee? employee = await currentEmployee.GetAsync(cancellationToken);

        return employee?.Role == EmployeeRole.Admin ? [RoomsManage] : [];
    }
}
