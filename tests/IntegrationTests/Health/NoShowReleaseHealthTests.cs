using System.Net;
using System.Text.Json;
using IntegrationTests.Clock;
using MeetingRoomSchedule.Api;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Features.Bookings;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntegrationTests.Health;

public sealed class NoShowReleaseHealthTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private WebApplicationFactory<Program> CreateIsolatedFactory(FakeDateTimeProvider clock) =>
        _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            // 每個測試使用獨立的假時鐘與新的 DI container，避免共用 heartbeat 互相干擾
            services.RemoveAll<IDateTimeProvider>();
            services.AddSingleton<IDateTimeProvider>(clock);
        }));

    private static void AssertHealthPayload(
        string body,
        string expectedStatus,
        string expectedNoShowStatus)
    {
        using var doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        root.GetProperty("status").GetString().ShouldBe(expectedStatus);
        JsonElement checks = root.GetProperty("checks");
        checks.GetProperty("database").GetString().ShouldBe("Healthy");
        checks.GetProperty("no-show-release").GetString().ShouldBe(expectedNoShowStatus);
    }

    private static void AssertLivePayload(string body)
    {
        using var doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        root.GetProperty("status").GetString().ShouldBe("Healthy");
        root.GetProperty("checks").EnumerateObject().ShouldBeEmpty();
    }

    [Fact]
    public async Task 執行一次RunOnceAsync後_健康端點回傳200且noShowRelease為Healthy()
    {
        var clock = new FakeDateTimeProvider();
        DateTime startedAt = clock.UtcNow;
        await using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(clock);
        using HttpClient client = isolatedFactory.CreateClient();
        NoShowReleaseWorker worker = isolatedFactory.Services.GetServices<IHostedService>()
            .OfType<NoShowReleaseWorker>()
            .Single();

        // 在啟動後 2 分鐘執行一次，再往後撥 3 分鐘（距離啟動已超過 3 分鐘），確認 heartbeat 有實際被更新
        clock.SetUtcNow(startedAt.AddMinutes(2));
        await worker.RunOnceAsync(CancellationToken.None);
        clock.SetUtcNow(startedAt.AddMinutes(5));

        using HttpResponseMessage response = await client.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync();
        AssertHealthPayload(body, "Healthy", "Healthy");
    }

    [Fact]
    public async Task 假時鐘往後撥超過3分鐘後_健康端點仍回傳200且狀態為Degraded()
    {
        var clock = new FakeDateTimeProvider();
        DateTime startedAt = clock.UtcNow;
        await using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(clock);
        using HttpClient client = isolatedFactory.CreateClient();
        NoShowReleaseWorker worker = isolatedFactory.Services.GetServices<IHostedService>()
            .OfType<NoShowReleaseWorker>()
            .Single();

        await worker.RunOnceAsync(CancellationToken.None);

        // 剛好 3 分鐘仍為 Healthy
        clock.SetUtcNow(startedAt.AddMinutes(3));
        using HttpResponseMessage atLimitResponse = await client.GetAsync("/health");
        atLimitResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHealthPayload(await atLimitResponse.Content.ReadAsStringAsync(), "Healthy", "Healthy");

        // 超過 3 分鐘變成 Degraded，但 HTTP 仍回 200
        clock.SetUtcNow(startedAt.AddMinutes(3).AddSeconds(1));
        using HttpResponseMessage overdueResponse = await client.GetAsync("/health");
        overdueResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHealthPayload(await overdueResponse.Content.ReadAsStringAsync(), "Degraded", "Degraded");
    }

    [Fact]
    public async Task 剛啟動尚未執行第一輪時_3分鐘內健康端點為Healthy()
    {
        var clock = new FakeDateTimeProvider();
        DateTime startedAt = clock.UtcNow;
        await using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(clock);
        using HttpClient client = isolatedFactory.CreateClient();

        using HttpResponseMessage initialResponse = await client.GetAsync("/health");
        initialResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHealthPayload(await initialResponse.Content.ReadAsStringAsync(), "Healthy", "Healthy");

        clock.SetUtcNow(startedAt.AddMinutes(3));
        using HttpResponseMessage withinThreeMinutesResponse = await client.GetAsync("/health");
        withinThreeMinutesResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHealthPayload(await withinThreeMinutesResponse.Content.ReadAsStringAsync(), "Healthy", "Healthy");
    }

    [Fact]
    public async Task 執行失敗的那一輪不更新heartbeat()
    {
        var clock = new FakeDateTimeProvider();
        DateTime startedAt = clock.UtcNow;
        var heartbeat = new NoShowReleaseHeartbeat(clock);
        using var worker = new NoShowReleaseWorker(
            new ThrowingScopeFactory(),
            NullLogger<NoShowReleaseWorker>.Instance,
            enabled: false,
            heartbeat: heartbeat);

        clock.SetUtcNow(startedAt.AddMinutes(5));

        await Should.NotThrowAsync(() => worker.RunOnceAsync(CancellationToken.None));

        heartbeat.LastActivityUtc.ShouldBe(startedAt);
    }

    [Fact]
    public async Task heartbeat逾時變成Degraded時_存活端點仍回傳200且為Healthy()
    {
        var clock = new FakeDateTimeProvider();
        DateTime startedAt = clock.UtcNow;
        await using WebApplicationFactory<Program> isolatedFactory = CreateIsolatedFactory(clock);
        using HttpClient client = isolatedFactory.CreateClient();

        clock.SetUtcNow(startedAt.AddMinutes(3).AddSeconds(1));

        using HttpResponseMessage healthResponse = await client.GetAsync("/health");
        healthResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHealthPayload(await healthResponse.Content.ReadAsStringAsync(), "Degraded", "Degraded");

        using HttpResponseMessage liveResponse = await client.GetAsync("/health/live");
        liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertLivePayload(await liveResponse.Content.ReadAsStringAsync());
    }

    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("模擬失敗");
    }
}
