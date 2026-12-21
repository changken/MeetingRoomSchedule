using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using Microsoft.EntityFrameworkCore;

namespace MeetingRoomSchedule.Api.Authentication;

internal sealed class CurrentEmployeeProvider(
    IHttpContextAccessor httpContextAccessor,
    ApplicationDbContext dbContext) : ICurrentEmployee
{
    public async Task<CurrentEmployee?> GetAsync(CancellationToken cancellationToken)
    {
        HttpContext? httpContext = httpContextAccessor.HttpContext;

        // JWT 的 sub 是 Supabase 使用者 id；對應 employees.auth_user_id
        string? sub = httpContext?.User.FindFirst("sub")?.Value;

        if (!Guid.TryParse(sub, out Guid authUserId))
        {
            return null;
        }

        Employee? employee = await dbContext.Employees
            .SingleOrDefaultAsync(e => e.AuthUserId == authUserId, cancellationToken);

        // 找不到 sub：第一次登入，用 JWT 的 email（不分大小寫）找還沒連結的 Employee 並記下 sub（範例 10.2）
        if (employee is null)
        {
            string? email = httpContext?.User.FindFirst("email")?.Value;
            if (string.IsNullOrWhiteSpace(email))
            {
                if (httpContext is not null)
                {
                    RequestLogContext.SetAccountId(httpContext, authUserId);
                }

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
                if (httpContext is not null)
                {
                    RequestLogContext.SetAccountId(httpContext, authUserId);
                }

                return null;
            }

            // 條件式 UPDATE：同時有兩個 sub 搶同一筆時，只有第一個連結得到，不會互相覆蓋
            int linked = await dbContext.Employees
                .Where(e => e.Id == employee.Id && e.AuthUserId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.AuthUserId, authUserId), cancellationToken);
            if (linked == 0)
            {
                // 輸了：重新用 sub 找；找不到代表這筆已被別的 sub 連結，回 null（403）
                employee = await dbContext.Employees
                    .AsNoTracking()
                    .SingleOrDefaultAsync(e => e.AuthUserId == authUserId, cancellationToken);
                if (employee is null)
                {
                    if (httpContext is not null)
                    {
                        RequestLogContext.SetAccountId(httpContext, authUserId);
                    }

                    return null;
                }
            }
        }

        if (httpContext is not null)
        {
            RequestLogContext.SetEmployee(httpContext, employee.Id, employee.DisplayName);
        }

        return new CurrentEmployee(employee.Id, employee.Email, employee.DisplayName, employee.Role);
    }
}
