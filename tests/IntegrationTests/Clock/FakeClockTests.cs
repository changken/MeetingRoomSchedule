using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Common;

namespace IntegrationTests.Clock;

public sealed class FakeClockTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private DateTime ResolveUtcNow()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow;
    }

    [Fact]
    public void 測試設定的現在時間_就是應用程式DI解析出來的IDateTimeProvider讀到的時間()
    {
        var now = new DateTime(2026, 11, 2, 1, 0, 0, DateTimeKind.Utc);

        _factory.Clock.SetUtcNow(now);

        ResolveUtcNow().ShouldBe(now);
    }

    [Fact]
    public void 重設時間後_可以改成另一個任意時間()
    {
        var later = new DateTime(2027, 1, 1, 8, 30, 0, DateTimeKind.Utc);

        _factory.Clock.SetUtcNow(later);

        ResolveUtcNow().ShouldBe(later);
    }

    // 前面的測試都改過時間；新測試開始時時鐘會被還原成預設值，不受影響
    [Fact]
    public void 新測試開始時_時鐘是預設值而不是前一個測試設定的時間()
    {
        ResolveUtcNow().ShouldBe(FakeDateTimeProvider.DefaultUtcNow);
    }
}
