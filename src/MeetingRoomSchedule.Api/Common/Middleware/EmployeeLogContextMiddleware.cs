using Serilog.Context;

namespace MeetingRoomSchedule.Api.Common.Middleware;

public sealed class EmployeeLogContextMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context)
    {
        if (RequestLogContext.TryGetEmployee(context, out Guid employeeId, out string displayName))
        {
            using (LogContext.PushProperty("EmployeeId", employeeId))
            using (LogContext.PushProperty("EmployeeDisplayName", displayName))
            {
                await next.Invoke(context);
            }

            return;
        }

        if (RequestLogContext.TryGetAccountId(context, out Guid accountId))
        {
            using (LogContext.PushProperty("AccountId", accountId))
            {
                await next.Invoke(context);
            }

            return;
        }

        await next.Invoke(context);
    }
}
