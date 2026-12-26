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

    [Theory]
    [InlineData("/booking-rules")]
    [InlineData("/rooms")]
    [InlineData("/rooms/available")]
    [InlineData("/rooms/{id}/schedule")]
    [InlineData("/bookings/mine")]
    [InlineData("/equipment")]
    public async Task 前端用到的查詢端點_200回應在OpenAPI文件有宣告JSON結構(string path)
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        JsonElement document = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        JsonElement ok = document.GetProperty("paths").GetProperty(path).GetProperty("get")
            .GetProperty("responses").GetProperty("200");

        ok.GetProperty("content").TryGetProperty("application/json", out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("/rooms/{id}/schedule", "from", true)]
    [InlineData("/rooms/{id}/schedule", "to", true)]
    [InlineData("/bookings/mine", "from", false)]
    [InlineData("/bookings/mine", "to", false)]
    public async Task 日期範圍的query參數在OpenAPI文件有宣告(string path, string name, bool required)
    {
        JsonElement parameter = (await GetQueryParametersAsync(path))
            .Single(p => p.GetProperty("name").GetString() == name);

        (parameter.TryGetProperty("required", out JsonElement value) && value.GetBoolean()).ShouldBe(required);
        parameter.GetProperty("schema").GetProperty("format").GetString().ShouldBe("date");
    }

    [Fact]
    public async Task 會議室時程不再宣告單日的date參數()
    {
        (await GetQueryParametersAsync("/rooms/{id}/schedule"))
            .Select(p => p.GetProperty("name").GetString())
            .ShouldNotContain("date");
    }

    private async Task<JsonElement[]> GetQueryParametersAsync(string path)
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        JsonElement document = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        return document.GetProperty("paths").GetProperty(path).GetProperty("get").GetProperty("parameters")
            .EnumerateArray()
            .Where(p => p.GetProperty("in").GetString() == "query")
            .ToArray();
    }

    [Fact]
    public async Task POST_bookings的201回應在OpenAPI文件有宣告JSON結構()
    {
        // 建立預約成功後前端要顯示回應的預約，沒宣告結構就拿不到型別
        HttpResponseMessage response = await HttpClient.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        JsonElement document = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        JsonElement created = document.GetProperty("paths").GetProperty("/bookings").GetProperty("post")
            .GetProperty("responses").GetProperty("201");

        created.GetProperty("content").TryGetProperty("application/json", out _).ShouldBeTrue();
    }
}
