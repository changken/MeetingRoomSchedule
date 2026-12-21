using System.Globalization;
using System.Net;
using System.Text.Json;
using MeetingRoomSchedule.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace IntegrationTests.Health;

public sealed class HealthEndpointTests : BaseIntegrationTest
{
    private const int PermitLimit = 2;

    private readonly IntegrationTestWebAppFactory _factory;

    public HealthEndpointTests(IntegrationTestWebAppFactory factory) : base(factory)
    {
        _factory = factory;
    }

    private static void AssertMinimalHealthShape(
        string body,
        string expectedStatus,
        Dictionary<string, string> expectedChecks)
    {
        using var doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;

        root.ValueKind.ShouldBe(JsonValueKind.Object);
        root.EnumerateObject().Select(p => p.Name).ShouldBe(["status", "checks"], ignoreOrder: true);
        root.GetProperty("status").GetString().ShouldBe(expectedStatus);

        JsonElement checks = root.GetProperty("checks");
        checks.ValueKind.ShouldBe(JsonValueKind.Object);

        var actualChecks = checks.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty);
        actualChecks.ShouldBe(expectedChecks);
    }

    private static async Task<HttpResponseMessage> SendWithForwardedIpAsync(
        HttpClient client,
        string path,
        string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", "https");
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task 存活端點_回傳200且僅包含狀態欄位()
    {
        using HttpResponseMessage response = await HttpClient.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/json; charset=utf-8");

        string body = await response.Content.ReadAsStringAsync();
        AssertMinimalHealthShape(body, "Healthy", []);
    }

    [Fact]
    public async Task 健康端點_資料庫連線正常時_回傳200且標示database為Healthy()
    {
        using HttpResponseMessage response = await HttpClient.GetAsync("/health");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.ToString().ShouldBe("application/json; charset=utf-8");

        string body = await response.Content.ReadAsStringAsync();
        AssertMinimalHealthShape(
            body,
            "Healthy",
            new Dictionary<string, string>
            {
                ["database"] = "Healthy",
                ["no-show-release"] = "Healthy"
            });
    }

    [Fact]
    public async Task 資料庫連不上時_存活端點仍回傳200_健康端點回傳503且不洩漏敏感資訊()
    {
        const string secretPassword = "super-secret-health-test-password";
        const string unreachableConnectionString =
            $"Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Password={secretPassword};Timeout=1;Command Timeout=1";

        await using var baseFactory = new WebApplicationFactory<Program>();
        await using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Database", unreachableConnectionString);
            builder.UseSetting("Database:ApplyMigrationsOnStartup", "false");
            builder.UseSetting("Supabase:Url", "https://localhost");
            builder.UseSetting("NoShowRelease:Enabled", "false");
            builder.UseSetting("DemoSeed:ApplyOnStartup", "false");
        });

        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage liveResponse = await client.GetAsync("/health/live");
        liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        string liveBody = await liveResponse.Content.ReadAsStringAsync();
        AssertMinimalHealthShape(liveBody, "Healthy", []);

        using HttpResponseMessage healthResponse = await client.GetAsync("/health");
        healthResponse.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        healthResponse.Content.Headers.ContentType?.ToString().ShouldBe("application/json; charset=utf-8");

        string healthBody = await healthResponse.Content.ReadAsStringAsync();
        AssertMinimalHealthShape(
            healthBody,
            "Unhealthy",
            new Dictionary<string, string>
            {
                ["database"] = "Unhealthy",
                ["no-show-release"] = "Healthy"
            });

        healthBody.ShouldNotContain(secretPassword);
        healthBody.ShouldNotContain("127.0.0.1");
        healthBody.ShouldNotContain("exception", Case.Insensitive);
        healthBody.ShouldNotContain("description", Case.Insensitive);
        healthBody.ShouldNotContain("duration", Case.Insensitive);
    }

    [Fact]
    public async Task 兩個健康端點都不需要BearerToken()
    {
        HttpClient.DefaultRequestHeaders.Authorization.ShouldBeNull();

        using HttpResponseMessage liveResponse = await HttpClient.GetAsync("/health/live");
        liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage healthResponse = await HttpClient.GetAsync("/health");
        healthResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task 超過全域限流額度後_健康端點仍回傳200且不消耗訪客額度()
    {
        const string clientIp = "203.0.113.50";

        using HttpClient client = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:Global:PermitLimit", PermitLimit.ToString(CultureInfo.InvariantCulture)))
            .CreateClient();

        // 先打超過限流額度的健康檢查請求，不應消耗一般端點的額度
        for (int i = 0; i < PermitLimit + 1; i++)
        {
            using HttpResponseMessage liveBefore = await SendWithForwardedIpAsync(client, "/health/live", clientIp);
            liveBefore.StatusCode.ShouldBe(HttpStatusCode.OK);

            using HttpResponseMessage healthBefore = await SendWithForwardedIpAsync(client, "/health", clientIp);
            healthBefore.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // 一般端點應該還保有完整額度
        for (int i = 0; i < PermitLimit; i++)
        {
            using HttpResponseMessage okResponse = await SendWithForwardedIpAsync(client, "/openapi/v1.json", clientIp);
            okResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using HttpResponseMessage limitedResponse = await SendWithForwardedIpAsync(client, "/openapi/v1.json", clientIp);
        limitedResponse.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // 額度耗盡後，兩個健康端點仍應正常回應 200
        using HttpResponseMessage liveAfter = await SendWithForwardedIpAsync(client, "/health/live", clientIp);
        liveAfter.StatusCode.ShouldBe(HttpStatusCode.OK);

        using HttpResponseMessage healthAfter = await SendWithForwardedIpAsync(client, "/health", clientIp);
        healthAfter.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
