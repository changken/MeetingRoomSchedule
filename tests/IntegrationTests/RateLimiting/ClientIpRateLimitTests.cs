using System.Globalization;
using System.Net;

namespace IntegrationTests.RateLimiting;

public sealed class ClientIpRateLimitTests : BaseIntegrationTest
{
    private const int PermitLimit = 2;

    private readonly IntegrationTestWebAppFactory _factory;

    public ClientIpRateLimitTests(IntegrationTestWebAppFactory factory) : base(factory)
    {
        _factory = factory;
    }

    // 把全域額度壓低，才測得到「超過額度」；視窗保持預設，測試期間不會重置
    private HttpClient CreateLimitedClient() =>
        _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:Global:PermitLimit", PermitLimit.ToString(CultureInfo.InvariantCulture))).CreateClient();

    private static async Task<HttpStatusCode> GetAsStatusAsync(
        HttpClient client, string forwardedFor, string path = "/openapi/v1.json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", "https");
        using HttpResponseMessage response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task 不同訪客各自有自己的額度()
    {
        using HttpClient client = CreateLimitedClient();

        for (int i = 0; i < PermitLimit; i++)
        {
            (await GetAsStatusAsync(client, "203.0.113.1")).ShouldBe(HttpStatusCode.OK);
        }

        (await GetAsStatusAsync(client, "203.0.113.1")).ShouldBe(HttpStatusCode.TooManyRequests);

        // 另一個訪客不受影響
        (await GetAsStatusAsync(client, "203.0.113.2")).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task 訪客自己偽造的轉發標頭不能換額度()
    {
        using HttpClient client = CreateLimitedClient();

        // 公開入口會把它看到的真實來源附加在 X-Forwarded-For 最後面；
        // 前面的值是訪客自己塞的，只取最後一個（ForwardLimit=1），否則換個值就能繞過限流
        for (int i = 0; i < PermitLimit; i++)
        {
            (await GetAsStatusAsync(client, $"198.51.100.{10 + i}, 203.0.113.9")).ShouldBe(HttpStatusCode.OK);
        }

        (await GetAsStatusAsync(client, "198.51.100.99, 203.0.113.9")).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task 沒帶token的請求也計入額度()
    {
        using HttpClient client = CreateLimitedClient();

        // 受保護的端點：沒帶 token 會被授權擋成 401，限流要排在授權之前才算得到
        for (int i = 0; i < PermitLimit; i++)
        {
            (await GetAsStatusAsync(client, "203.0.113.5", "/booking-rules")).ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await GetAsStatusAsync(client, "203.0.113.5", "/booking-rules")).ShouldBe(HttpStatusCode.TooManyRequests);
    }
}
