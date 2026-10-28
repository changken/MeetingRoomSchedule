using Microsoft.EntityFrameworkCore;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;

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

        Employee? employee = await dbContext.Employees
            .SingleOrDefaultAsync(e => e.AuthUserId == authUserId, cancellationToken);

        // 找不到 sub：第一次登入，用 JWT 的 email（不分大小寫）找還沒連結的 Employee 並記下 sub（範例 10.2）
        if (employee is null)
        {
            string? email = httpContextAccessor.HttpContext?.User.FindFirst("email")?.Value;
            if (string.IsNullOrWhiteSpace(email))
            {
                return null;
            }

            // ILIKE 不分大小寫；email 內的 \ % _ 先跳脫，避免被當成萬用字元
            string pattern = email.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            employee = await dbContext.Employees
                .FirstOrDefaultAsync(
                    e => e.AuthUserId == null && EF.Functions.ILike(e.Email, pattern),
                    cancellationToken);
            if (employee is null)
            {
                return null;
            }

            employee.LinkAuthUser(authUserId);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new CurrentEmployee(employee.Id, employee.Email, employee.DisplayName, employee.Role);
    }
}
