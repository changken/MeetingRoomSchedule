namespace IntegrationTests.Cors;

public sealed class CorsPreflightTests : BaseIntegrationTest
{
    private const string AllowedOrigin = "https://web.example.com";

    private readonly IntegrationTestWebAppFactory _factory;

    public CorsPreflightTests(IntegrationTestWebAppFactory factory) : base(factory)
    {
        _factory = factory;
    }

    // 前端與 API 是不同網域，每個帶 Authorization 的請求都會先送 preflight
    private HttpClient CreateClientAllowing(string origin) =>
        _factory.WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", origin)).CreateClient();

    private static HttpRequestMessage Preflight(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/rooms");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return request;
    }

    [Fact]
    public async Task 允許的來源可以通過preflight()
    {
        using HttpClient client = CreateClientAllowing(AllowedOrigin);
        using HttpRequestMessage request = Preflight(AllowedOrigin);

        HttpResponseMessage response = await client.SendAsync(request);

        response.IsSuccessStatusCode.ShouldBeTrue();
        response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([AllowedOrigin]);
    }

    [Fact]
    public async Task 不在清單內的來源不會拿到允許標頭()
    {
        using HttpClient client = CreateClientAllowing(AllowedOrigin);
        using HttpRequestMessage request = Preflight("https://evil.example.com");

        HttpResponseMessage response = await client.SendAsync(request);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Fact]
    public async Task preflight回應帶有快取時間_瀏覽器不必每個請求都多一次來回()
    {
        using HttpClient client = CreateClientAllowing(AllowedOrigin);
        using HttpRequestMessage request = Preflight(AllowedOrigin);

        HttpResponseMessage response = await client.SendAsync(request);

        // 7200 秒是 Chrome 的上限（Firefox 上限更高）；設更大的值也會被截到 7200
        response.Headers.GetValues("Access-Control-Max-Age").ShouldBe(["7200"]);
    }
}
