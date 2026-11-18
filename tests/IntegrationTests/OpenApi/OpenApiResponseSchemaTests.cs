using System.Text.Json;

namespace IntegrationTests.OpenApi;

public sealed class OpenApiResponseSchemaTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GET_me的200回應在OpenAPI文件有宣告JSON結構()
    {
        // 前端的 API 型別由 OpenAPI 文件產生；沒宣告回應結構，產生的型別就拿不到 /me 的欄位
        HttpResponseMessage response = await HttpClient.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        JsonElement document = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        JsonElement ok = document.GetProperty("paths").GetProperty("/me").GetProperty("get")
            .GetProperty("responses").GetProperty("200");

        ok.GetProperty("content").TryGetProperty("application/json", out _).ShouldBeTrue();
    }
}
