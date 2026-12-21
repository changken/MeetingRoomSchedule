using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MeetingRoomSchedule.Api.Common.Extensions;

public static class HealthCheckExtensions
{
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        // 存活探針：不檢查任何相依服務，程式能回應即為 200
        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = WriteMinimalHealthResponse
        })
        .AllowAnonymous()
        .DisableRateLimiting();

        // 整體健康狀態：檢查 DB 等相依服務，供維運人工檢視（不接 ACA probe）
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
            },
            ResponseWriter = WriteMinimalHealthResponse
        })
        .AllowAnonymous()
        .DisableRateLimiting();

        return app;
    }

    // 只輸出整體狀態與各項檢查的狀態，避免對外洩漏例外訊息、描述、耗時或 data
    private static Task WriteMinimalHealthResponse(HttpContext httpContext, HealthReport report)
    {
        httpContext.Response.ContentType = "application/json; charset=utf-8";

        var payload = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.Status.ToString())
        };

        return httpContext.Response.WriteAsync(JsonSerializer.Serialize(payload));
    }
}
