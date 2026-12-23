using MeetingRoomSchedule.Api.Common.Middleware;

namespace MeetingRoomSchedule.Api.Common.Extensions;

public static class MiddlewareExtensions
{
    public static IApplicationBuilder UseRequestContextLogging(this IApplicationBuilder app)
    {
        app.UseMiddleware<RequestContextLoggingMiddleware>();

        return app;
    }

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
    {
        app.UseMiddleware<SecurityHeadersMiddleware>();

        return app;
    }

    public static IApplicationBuilder UseEmployeeLogContext(this IApplicationBuilder app)
    {
        app.UseMiddleware<EmployeeLogContextMiddleware>();

        return app;
    }
}
