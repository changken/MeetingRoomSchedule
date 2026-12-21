using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRoomSchedule.Api.Common;

internal sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    ICorsService corsService,
    ICorsPolicyProvider corsPolicyProvider)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        string requestId = RequestId.Get(httpContext);

        logger.LogError(exception, "Unhandled exception occurred");

        // ExceptionHandlerMiddleware 在呼叫 TryHandleAsync 前會清除回應標頭，這裡必須補回
        httpContext.Response.Headers[RequestId.HeaderName] = requestId;

        if (httpContext.Request.Headers.ContainsKey("Origin"))
        {
            CorsPolicy? policy = await corsPolicyProvider.GetPolicyAsync(httpContext, null);
            if (policy is not null)
            {
                CorsResult corsResult = corsService.EvaluatePolicy(httpContext, policy);
                corsService.ApplyResult(corsResult, httpContext.Response);
            }
        }

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Type = "https://datatracker.ietf.org/doc/html/rfc7231#section-6.6.1",
            Title = "Server failure"
        };
        problemDetails.Extensions["traceId"] = requestId;

        httpContext.Response.StatusCode = problemDetails.Status.Value;

        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        return true;
    }
}
