using Microsoft.AspNetCore.Authorization;

namespace MeetingRoomSchedule.Api.Authorization;

internal sealed class PermissionRequirement : IAuthorizationRequirement
{
    public PermissionRequirement(string permission)
    {
        Permission = permission;
    }

    public string Permission { get; }
}
