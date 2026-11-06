// 假 handler 的生命週期交給 HttpClient 工廠，測試內不需要 Dispose
#pragma warning disable CA2000
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MeetingRoomSchedule.Api;
using MeetingRoomSchedule.Api.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntegrationTests.Auth;

/// <summary>Demo 登入代理：以假的 HttpMessageHandler 取代 Supabase，不連真正的 Supabase。</summary>
/// <remarks>登入代理不碰資料庫，所以不用 Testcontainers，自己建一個輕量的 WebApplicationFactory。</remarks>
public sealed class LoginTests
{
    private static HttpClient CreateClientWith(FakeSupabaseHandler handler, int? authPermitLimit = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Production 環境不會在啟動時套用 migration（Development 才會）
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=localhost;Database=unused");
            builder.UseSetting("NoShowRelease:Enabled", "false");
            builder.UseSetting("RateLimiting:Global:PermitLimit", "100000");
            builder.UseSetting("Supabase:Url", "https://demo.supabase.test");
            builder.UseSetting("Supabase:AnonKey", "test-anon-key");
            if (authPermitLimit is not null)
            {
                builder.UseSetting("RateLimiting:Authentication:PermitLimit", authPermitLimit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            builder.ConfigureServices(services => services
                .AddHttpClient<SupabaseAuthClient>()
                .ConfigurePrimaryHttpMessageHandler(() => handler));
        }).CreateClient();

    [Fact]
    public async Task 帳密正確時只回傳access_token與到期時間()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK,
            """{"access_token":"jwt-abc","token_type":"bearer","expires_in":3600,"refresh_token":"secret-refresh","user":{"id":"x"}}""");
        HttpClient client = CreateClientWith(handler);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/auth/login", new { email = "alice@example.com", password = "pw" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string raw = await response.Content.ReadAsStringAsync();
        JsonElement body = JsonSerializer.Deserialize<JsonElement>(raw);
        body.GetProperty("accessToken").GetString().ShouldBe("jwt-abc");
        body.GetProperty("expiresIn").GetInt32().ShouldBe(3600);
        raw.ShouldNotContain("secret-refresh");
        body.EnumerateObject().Count().ShouldBe(2);
    }

    [Fact]
    public async Task 呼叫Supabase時帶上密碼登入端點與anon_key()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK, """{"access_token":"t","expires_in":60}""");
        HttpClient client = CreateClientWith(handler);

        await client.PostAsJsonAsync("/auth/login", new { email = "alice@example.com", password = "pw" });

        handler.Request!.RequestUri!.ToString()
            .ShouldBe("https://demo.supabase.test/auth/v1/token?grant_type=password");
        handler.Request.Headers.GetValues("apikey").Single().ShouldBe("test-anon-key");
        JsonElement sent = JsonSerializer.Deserialize<JsonElement>(handler.RequestBody!);
        sent.GetProperty("email").GetString().ShouldBe("alice@example.com");
        sent.GetProperty("password").GetString().ShouldBe("pw");
    }

    [Fact]
    public async Task Supabase回報登入失敗時統一回401且不洩漏內部訊息()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.BadRequest,
            """{"error":"invalid_grant","error_description":"Invalid login credentials INTERNAL-DETAIL"}""");
        HttpClient client = CreateClientWith(handler);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/auth/login", new { email = "alice@example.com", password = "wrong" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        string raw = await response.Content.ReadAsStringAsync();
        raw.ShouldNotContain("INTERNAL-DETAIL");
        raw.ShouldNotContain("invalid_grant");
    }

    [Fact]
    public async Task Supabase連線失敗時回503而不是401()
    {
        var handler = new FakeSupabaseHandler(new HttpRequestException("boom"));
        HttpClient client = CreateClientWith(handler);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/auth/login", new { email = "alice@example.com", password = "pw" });

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task 缺少email或密碼時回400且不呼叫Supabase()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK, """{"access_token":"t","expires_in":60}""");
        HttpClient client = CreateClientWith(handler);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/auth/login", new { email = "", password = "" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        handler.Request.ShouldBeNull();
    }

    [Fact]
    public async Task 不檢查Account是否已連結Employee()
    {
        // 這個 email 沒有對應的 Employee，登入代理仍然回 token
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK, """{"access_token":"t","expires_in":60}""");
        HttpClient client = CreateClientWith(handler);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/auth/login", new { email = "stranger@example.com", password = "pw" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task 超過authentication速率限制時回429()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK, """{"access_token":"t","expires_in":60}""");
        HttpClient client = CreateClientWith(handler, authPermitLimit: 2);
        var payload = new { email = "alice@example.com", password = "pw" };

        (await client.PostAsJsonAsync("/auth/login", payload)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/auth/login", payload)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/auth/login", payload)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task 經過代理時_速率限制依X_Forwarded_For的來源IP分開計算()
    {
        var handler = new FakeSupabaseHandler(HttpStatusCode.OK, """{"access_token":"t","expires_in":60}""");
        HttpClient client = CreateClientWith(handler, authPermitLimit: 1);

        // cloudflared 後面所有訪客的連線 IP 都一樣，要靠 X-Forwarded-For 區分
        (await LoginFromAsync(client, "203.0.113.1")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await LoginFromAsync(client, "203.0.113.2")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await LoginFromAsync(client, "203.0.113.1")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    private static async Task<HttpResponseMessage> LoginFromAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = JsonContent.Create(new { email = "alice@example.com", password = "pw" })
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request);
    }

    private sealed class FakeSupabaseHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body = "";
        private readonly Exception? _exception;

        public FakeSupabaseHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        public FakeSupabaseHandler(Exception exception) => _exception = exception;

        public HttpRequestMessage? Request { get; private set; }

        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            if (_exception is not null)
            {
                throw _exception;
            }

            return new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };
        }
    }
}
