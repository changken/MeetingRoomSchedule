using System.Diagnostics;

namespace MeetingRoomSchedule.Api.Common;

public static class RequestId
{
    public const string HeaderName = "X-Request-Id";

    // 一律由伺服器產生並對齊 OTel TraceId，不採用客戶端送來的標頭
    public static string Get(HttpContext context) =>
        Activity.Current is { TraceId: var traceId } && traceId != default
            ? traceId.ToString()
            : context.TraceIdentifier;
}
