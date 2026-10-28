using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Me;

/// <summary>範例 10.2：第一次登入時用 email 連結 sub。</summary>
public sealed class FirstLoginLinkTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 尚未連結的Employee第一次呼叫GetMe_回200並記下sub()
    {
        var sub = Guid.NewGuid();
        Employee alice = await _factory.CreateEmployeeAsync("first-alice@example.com", "Alice");
        Authenticate(TestJwt.Create(sub, "first-alice@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(alice.Id);
        (await _factory.GetEmployeeAsync(alice.Id)).AuthUserId.ShouldBe(sub);
    }

    [Fact]
    public async Task 連結之後同一個sub換了email再呼叫_仍認得原本的Employee()
    {
        var sub = Guid.NewGuid();
        Employee alice = await _factory.CreateEmployeeAsync("relink-alice@example.com", "Alice");
        Authenticate(TestJwt.Create(sub, "relink-alice@example.com"));
        (await HttpClient.GetAsync("/me")).StatusCode.ShouldBe(HttpStatusCode.OK);

        Authenticate(TestJwt.Create(sub, "changed@example.com"));
        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(alice.Id);
    }

    [Fact]
    public async Task email大小寫不同_第一次登入也能連結()
    {
        var sub = Guid.NewGuid();
        Employee alice = await _factory.CreateEmployeeAsync("case-alice@example.com", "Alice");
        Authenticate(TestJwt.Create(sub, "Case-Alice@Example.COM"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _factory.GetEmployeeAsync(alice.Id)).AuthUserId.ShouldBe(sub);
    }

    [Fact]
    public async Task 已連結給別的sub的Employee_不會因為email相同被另一個sub搶走()
    {
        var ownerSub = Guid.NewGuid();
        var otherSub = Guid.NewGuid();
        Employee alice = await _factory.CreateEmployeeAsync("taken-alice@example.com", "Alice", authUserId: ownerSub);
        Authenticate(TestJwt.Create(otherSub, "taken-alice@example.com"));

        HttpResponseMessage response = await HttpClient.GetAsync("/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _factory.GetEmployeeAsync(alice.Id)).AuthUserId.ShouldBe(ownerSub);
    }
}
