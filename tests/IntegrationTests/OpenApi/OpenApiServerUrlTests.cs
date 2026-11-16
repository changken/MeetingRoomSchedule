using System.Text.Json;

namespace IntegrationTests.OpenApi;

public sealed class OpenApiServerUrlTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task 經過HTTPS代理時_OpenAPI文件的server網址是https()
    {
        // cloudflared 對外是 HTTPS、對容器是 HTTP；server 網址若是 http，Scalar 送出的請求會被瀏覽器當成 mixed content 擋掉
        using var request = new HttpRequestMessage(HttpMethod.Get, "/openapi/v1.json");
        request.Headers.Add("X-Forwarded-For", "203.0.113.1");
        request.Headers.Add("X-Forwarded-Proto", "https");

        HttpResponseMessage response = await HttpClient.SendAsync(request);

        response.EnsureSuccessStatusCode();
        JsonElement document = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        document.GetProperty("servers")[0].GetProperty("url").GetString()!.ShouldStartWith("https://");
    }
}
