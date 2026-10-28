using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Database;

namespace MeetingRoomSchedule.Api.Authentication;

internal sealed class CurrentEmployeeProvider(
    IHttpContextAccessor httpContextAccessor,
    ApplicationDbContext dbContext) : ICurrentEmployee
{
    public async Task<CurrentEmployee?> GetAsync(CancellationToken cancellationToken)
    {
        // JWT 的 sub 是 Supabase 使用者 id；對應 employees.auth_user_id
        string? sub = httpContextAccessor.HttpContext?.User.FindFirst("sub")?.Value;

        if (!Guid.TryParse(sub, out Guid authUserId))
        {
            return null;
        }

        return await dbContext.Employees
            .Where(e => e.AuthUserId == authUserId)
            .Select(e => new CurrentEmployee(e.Id, e.Email, e.DisplayName, e.Role))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
