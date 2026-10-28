using MeetingRoomSchedule.Api.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace MeetingRoomSchedule.Api.Authorization;

/// <summary>「是 Employee」：token 有效但 employees 找不到對應的 Account 時不通過，授權結果為 403（範例 10.1）。</summary>
internal sealed class EmployeeRequirement : IAuthorizationRequirement;

internal sealed class EmployeeAuthorizationHandler(ICurrentEmployee currentEmployee)
    : AuthorizationHandler<EmployeeRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        EmployeeRequirement requirement)
    {
        if (await currentEmployee.GetAsync(CancellationToken.None) is not null)
        {
            context.Succeed(requirement);
        }
    }
}
