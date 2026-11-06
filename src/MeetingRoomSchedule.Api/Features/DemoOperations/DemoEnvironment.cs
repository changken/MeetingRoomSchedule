namespace MeetingRoomSchedule.Api.Features.DemoOperations;

public static class DemoEnvironment
{
    /// <summary>Development 或 Testing 才算 Demo 環境；Production 一律不開放 Scalar 與自動 migration。</summary>
    public static bool IsDemoEnvironment(this IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Testing");
}
