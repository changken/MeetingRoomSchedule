using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Me;

public sealed class GetMeTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 已連結的Employee呼叫GetMe_回200與自己的資料()
    {
        var sub = Guid.NewGuid();
        Employee alice = await _factory.CreateEmployeeAsync("alice@example.com", "Alice", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, "alice@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(alice.Id);
        body.GetProperty("email").GetString().ShouldBe("alice@example.com");
        body.GetProperty("displayName").GetString().ShouldBe("Alice");
        body.GetProperty("role").GetString().ShouldBe("employee");
    }

    [Fact]
    public async Task Admin呼叫GetMe_角色是admin()
    {
        var sub = Guid.NewGuid();
        await _factory.CreateEmployeeAsync("dave@example.com", "Dave", EmployeeRole.Admin, sub);
        Authenticate(TestJwt.Create(sub, "dave@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("role").GetString().ShouldBe("admin");
    }

    [Fact]
    public async Task 沒帶token呼叫GetMe_回401()
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token有效但不是Employee_呼叫GetMe回403()
    {
        // 範例 10.1：employees 裡找不到對應的 Account
        Authenticate(TestJwt.Create(Guid.NewGuid(), "stranger@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task 簽章無效的token呼叫GetMe_回401()
    {
        var sub = Guid.NewGuid();
        await _factory.CreateEmployeeAsync("bob@example.com", "Bob", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.CreateWithWrongKey(sub, "bob@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
