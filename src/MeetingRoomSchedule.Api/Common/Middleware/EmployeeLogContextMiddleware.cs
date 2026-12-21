using Serilog.Context;

namespace MeetingRoomSchedule.Api.Common.Middleware;

public sealed class EmployeeLogContextMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context)
    {
        if (RequestLogContext.TryGetEmployee(context, out Guid employeeId, out string displayName))
        {
            using (LogContext.PushProperty(RequestLogContext.EmployeeIdProperty, employeeId))
            using (LogContext.PushProperty(RequestLogContext.EmployeeDisplayNameProperty, displayName))
            {
                await next.Invoke(context);
            }

            return;
        }

        if (RequestLogContext.TryGetAccountId(context, out Guid accountId))
        {
            using (LogContext.PushProperty(RequestLogContext.AccountIdProperty, accountId))
            {
                await next.Invoke(context);
            }

            return;
        }

        await next.Invoke(context);
    }
}
