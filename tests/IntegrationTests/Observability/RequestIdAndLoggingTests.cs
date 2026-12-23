using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Behaviors;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Serilog.Events;

namespace IntegrationTests.Observability;

public sealed class RequestIdAndLoggingTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private const string AllowedOrigin = "https://web.example.com";

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static string GetRequestId(HttpResponseMessage response)
    {
        response.Headers.TryGetValues(RequestId.HeaderName, out IEnumerable<string>? values).ShouldBeTrue();
        string requestId = values!.Single();
        requestId.ShouldNotBeNullOrWhiteSpace();
        return requestId;
    }

    private static bool ContainsSensitiveText(LogEvent logEvent, string sensitive)
    {
        if (logEvent.RenderMessage(CultureInfo.InvariantCulture).Contains(sensitive, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (logEvent.Exception?.ToString().Contains(sensitive, StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        return logEvent.Properties.Any(p =>
            p.Value.ToString().Contains(sensitive, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task 每個回應都有X_Request_Id_且不採用客戶端的Correlation_Id()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/openapi/v1.json");
        request.Headers.Add("Correlation-Id", "client-supplied-correlation-id");

        HttpResponseMessage response = await HttpClient.SendAsync(request);

        string requestId = GetRequestId(response);
        requestId.ShouldNotBe("client-supplied-correlation-id");
    }

    [Fact]
    public async Task CORS回應包含Access_Control_Expose_Headers放行X_Request_Id()
    {
        using HttpClient client = _factory
            .WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin))
            .CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/openapi/v1.json");
        request.Headers.Add("Origin", AllowedOrigin);

        HttpResponseMessage response = await client.SendAsync(request);

        response.IsSuccessStatusCode.ShouldBeTrue();
        response.Headers.TryGetValues("Access-Control-Expose-Headers", out IEnumerable<string>? exposed)
            .ShouldBeTrue();
        exposed!.SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries))
            .ShouldContain(h => string.Equals(h, RequestId.HeaderName, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task 錯誤回應4xx的ProblemDetails帶同一個traceId()
    {
        var sub = Guid.NewGuid();
        string email = $"err-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Error Tester", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        string requestId = GetRequestId(response);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("traceId").GetString().ShouldBe(requestId);
    }

    [Fact]
    public async Task 未處理例外500回應的X_Request_Id與traceId一致且記成Error()
    {
        var sub = Guid.NewGuid();
        string email = $"boom-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Boom Tester", EmployeeRole.Employee, sub);
        string token = TestJwt.Create(sub, email);

        using HttpClient client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>>();
                services.AddScoped<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>, ThrowingBookingRulesHandler>();
            }))
            .CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync("/booking-rules");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        string requestId = GetRequestId(response);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("traceId").GetString().ShouldBe(requestId);

        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        logs.ShouldNotBeEmpty();
        logs.ShouldContain(e => e.Level == LogEventLevel.Error);
    }

    [Fact]
    public async Task 未處理例外500回應保留CORS允許來源與X_Request_Id露出標頭()
    {
        var sub = Guid.NewGuid();
        string email = $"boom-cors-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Boom CORS Tester", EmployeeRole.Employee, sub);
        string token = TestJwt.Create(sub, email);

        using HttpClient client = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>>();
                    services.AddScoped<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>, ThrowingBookingRulesHandler>();
                });
            })
            .CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Get, "/booking-rules");
        allowedRequest.Headers.Add("Origin", AllowedOrigin);
        HttpResponseMessage allowedResponse = await client.SendAsync(allowedRequest);

        allowedResponse.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        allowedResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out IEnumerable<string>? allowOrigin)
            .ShouldBeTrue();
        allowOrigin!.Single().ShouldBe(AllowedOrigin);
        allowedResponse.Headers.TryGetValues("Access-Control-Expose-Headers", out IEnumerable<string>? exposed)
            .ShouldBeTrue();
        exposed!.SelectMany(v => v.Split(',', StringSplitOptions.TrimEntries))
            .ShouldContain(h => string.Equals(h, RequestId.HeaderName, StringComparison.OrdinalIgnoreCase));

        string requestId = GetRequestId(allowedResponse);
        JsonElement body = await allowedResponse.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("traceId").GetString().ShouldBe(requestId);

        using var disallowedRequest = new HttpRequestMessage(HttpMethod.Get, "/booking-rules");
        disallowedRequest.Headers.Add("Origin", "https://evil.example.com");
        HttpResponseMessage disallowedResponse = await client.SendAsync(disallowedRequest);

        disallowedResponse.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        disallowedResponse.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    [Fact]
    public async Task 未授權401回應也帶X_Request_Id()
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        GetRequestId(response);
    }

    [Fact]
    public async Task ErrorType為Failure時LoggingDecorator記成Error()
    {
        var sub = Guid.NewGuid();
        string email = $"failure-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Failure Tester", EmployeeRole.Employee, sub);
        string token = TestJwt.Create(sub, email);

        using HttpClient client = _factory
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                // AddApplication 的 TryDecorate 已套在原本註冊上；替換後需重新包回 LoggingDecorator 才會驗證到它
                services.RemoveAll<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>>();
                services.AddScoped<FailingBookingRulesHandler>();
                services.AddScoped<IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>>(sp =>
                    new LoggingDecorator.QueryHandler<GetBookingRules.Query, GetBookingRules.Response>(
                        sp.GetRequiredService<FailingBookingRulesHandler>(),
                        sp.GetRequiredService<ILogger<LoggingDecorator.QueryHandler<GetBookingRules.Query, GetBookingRules.Response>>>()));
            }))
            .CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await client.GetAsync("/booking-rules");

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        string requestId = GetRequestId(response);
        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        LogEvent decoratorLog = logs.Single(e => e.MessageTemplate.Text.StartsWith("Completed query", StringComparison.Ordinal));
        decoratorLog.Level.ShouldBe(LogEventLevel.Error);
    }

    [Fact]
    public async Task 請求摘要含EmployeeId與EmployeeDisplayName_且不含email與token()
    {
        var sub = Guid.NewGuid();
        string email = $"privacy-{Guid.NewGuid():N}@example.com";
        string displayName = "隱私測試員工";
        Employee employee = await _factory.CreateEmployeeAsync(email, displayName, EmployeeRole.Employee, sub);
        string token = TestJwt.Create(sub, email);
        Authenticate(token);

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string requestId = GetRequestId(response);

        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        logs.ShouldNotBeEmpty();

        LogEvent summary = logs.Single(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal));
        InMemoryLogSink.GetScalarString(summary, "EmployeeId").ShouldBe(employee.Id.ToString());
        InMemoryLogSink.GetScalarString(summary, "EmployeeDisplayName").ShouldBe(displayName);
        InMemoryLogSink.GetScalarString(summary, "RequestId").ShouldBe(requestId);

        foreach (LogEvent logEvent in logs)
        {
            ContainsSensitiveText(logEvent, email).ShouldBeFalse();
            ContainsSensitiveText(logEvent, token).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task 狀態403的非EmployeeAccount請求摘要只記AccountId_不含Employee資訊email與token()
    {
        var accountId = Guid.NewGuid();
        string email = $"stranger-{Guid.NewGuid():N}@example.com";
        string token = TestJwt.Create(accountId, email);
        Authenticate(token);

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        string requestId = GetRequestId(response);

        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        logs.ShouldNotBeEmpty();

        LogEvent summary = logs.Single(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal));
        InMemoryLogSink.GetScalarString(summary, "AccountId").ShouldBe(accountId.ToString());
        summary.Properties.ContainsKey("EmployeeId").ShouldBeFalse();
        summary.Properties.ContainsKey("EmployeeDisplayName").ShouldBeFalse();

        foreach (LogEvent logEvent in logs)
        {
            ContainsSensitiveText(logEvent, email).ShouldBeFalse();
            ContainsSensitiveText(logEvent, token).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    public async Task health端點不產生請求摘要log(string path)
    {
        HttpResponseMessage response = await HttpClient.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string requestId = GetRequestId(response);
        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        logs.ShouldNotContain(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 業務錯誤409記成Warning而非Error()
    {
        var sub = Guid.NewGuid();
        string email = $"admin-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Admin Log Tester", EmployeeRole.Admin, sub);
        Authenticate(TestJwt.Create(sub, email));

        string roomName = $"Room-{Guid.NewGuid():N}";
        HttpResponseMessage created = await HttpClient.PostAsJsonAsync("/rooms", new { name = roomName, capacity = 8 });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage conflict = await HttpClient.PostAsJsonAsync("/rooms", new { name = roomName, capacity = 4 });
        conflict.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        string requestId = GetRequestId(conflict);

        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        LogEvent decoratorLog = logs.Single(e => e.MessageTemplate.Text.StartsWith("Completed command", StringComparison.Ordinal));
        decoratorLog.Level.ShouldBe(LogEventLevel.Warning);

        // 確認只有 EF Core 捕捉預期 DB 約束衝突（23505）可能記 Error；請求摘要與 Decorator 皆非 Error
        LogEvent summary = logs.Single(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal));
        summary.Level.ShouldBe(LogEventLevel.Information);
        logs.Where(e => e.Level == LogEventLevel.Error)
            .ShouldAllBe(e => (InMemoryLogSink.GetScalarString(e, "SourceContext") ?? string.Empty)
                .StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal));
    }

    [Fact]
    public async Task log事件的RequestId與回應header一致()
    {
        var sub = Guid.NewGuid();
        string email = $"corr-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "ReqId Tester", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));

        HttpResponseMessage response = await HttpClient.GetAsync("/booking-rules");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string requestId = GetRequestId(response);

        IReadOnlyList<LogEvent> logs = _factory.LogSink.ForRequest(requestId);
        logs.ShouldNotBeEmpty();
        logs.ShouldAllBe(e => InMemoryLogSink.GetScalarString(e, "RequestId") == requestId);
    }

    [Fact]
    public async Task Production環境可正常啟動並完成請求且帶X_Request_Id()
    {
        using HttpClient client = _factory
            .WithWebHostBuilder(builder => builder.UseEnvironment("Production"))
            .CreateClient();

        var sub = Guid.NewGuid();
        string email = $"prod-{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Prod Tester", EmployeeRole.Employee, sub);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(sub, email));

        HttpResponseMessage response = await client.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        string requestId = GetRequestId(response);
        _factory.LogSink.ForRequest(requestId)
            .ShouldContain(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal));
    }

    private sealed class ThrowingBookingRulesHandler : IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>
    {
        public Task<Result<GetBookingRules.Response>> Handle(GetBookingRules.Query query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("測試未處理例外");
    }

    private sealed class FailingBookingRulesHandler : IQueryHandler<GetBookingRules.Query, GetBookingRules.Response>
    {
        public Task<Result<GetBookingRules.Response>> Handle(GetBookingRules.Query query, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<GetBookingRules.Response>(Error.Failure("Test.Failure", "模擬系統錯誤")));
    }
}
