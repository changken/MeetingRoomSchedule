using MeetingRoomSchedule.Api.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace MeetingRoomSchedule.Api.Authorization;

/// <summary>「是 Employee」：token 有效但 employees 找不到對應的 Account 時不通過，授權結果為 403（範例 10.1）。</summary>
internal sealed class EmployeeRequirement : IAuthorizationRequirement;

internal sealed class EmployeeAuthorizationHandler(ICurrentEmployee currentEmployee, IHttpContextAccessor httpContextAccessor)
    : AuthorizationHandler<EmployeeRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        EmployeeRequirement requirement)
    {
        // 帶入 request 的取消權杖，client 中斷時就不用繼續查 DB
        CancellationToken cancellationToken = httpContextAccessor.HttpContext?.RequestAborted ?? CancellationToken.None;

        if (await currentEmployee.GetAsync(cancellationToken) is not null)
        {
            context.Succeed(requirement);
        }
    }
}
