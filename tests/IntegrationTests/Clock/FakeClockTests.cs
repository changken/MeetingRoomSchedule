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

    // 不依賴 xunit 的執行順序：同一個測試內先改時間，再用 BaseIntegrationTest 建構子裡的同一個還原動作，確認回到預設值
    [Fact]
    public void 改過時間後_Reset會把時鐘還原成預設值()
    {
        _factory.Clock.SetUtcNow(new DateTime(2030, 5, 5, 5, 5, 5, DateTimeKind.Utc));

        _factory.Clock.Reset();

        ResolveUtcNow().ShouldBe(FakeDateTimeProvider.DefaultUtcNow);
    }
}
