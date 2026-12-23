using Serilog.Context;
using Serilog.Core;
using Serilog.Events;

namespace MeetingRoomSchedule.Api.Common.Middleware;

public sealed class RequestContextLoggingMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext context)
    {
        string requestId = RequestId.Get(context);
        context.Response.Headers[RequestId.HeaderName] = requestId;

        // 用 AddOrUpdateProperty 覆蓋 ASP.NET Core Hosting scope 預設塞入的 TraceIdentifier，
        // 讓同一個請求的所有 log（含 ILogger 與 Serilog）都帶同一個 X-Request-Id
        using (LogContext.Push(new RequestIdEnricher(requestId)))
        {
            await next.Invoke(context);
        }
    }

    private sealed class RequestIdEnricher(string requestId) : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
            logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("RequestId", requestId));
    }
}
