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

    [Fact]
    public async Task 兩個不同sub同時第一次登入同一個email_只有一個連結成功_另一個回403()
    {
        Employee alice = await _factory.CreateEmployeeAsync("race-alice@example.com", "Alice");
        var subA = Guid.NewGuid();
        var subB = Guid.NewGuid();

        HttpClient clientA = _factory.CreateClient();
        clientA.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestJwt.Create(subA, "race-alice@example.com"));
        HttpClient clientB = _factory.CreateClient();
        clientB.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestJwt.Create(subB, "race-alice@example.com"));

        HttpResponseMessage[] responses = await Task.WhenAll(clientA.GetAsync("/me"), clientB.GetAsync("/me"));

        responses.Select(r => r.StatusCode).OrderBy(c => c)
            .ShouldBe([HttpStatusCode.OK, HttpStatusCode.Forbidden]);
        Guid? linked = (await _factory.GetEmployeeAsync(alice.Id)).AuthUserId;
        linked.ShouldBeOneOf(subA, subB);
    }

    [Fact]
    public async Task email只差大小寫的兩個Employee_資料庫拒絕第二筆()
    {
        await _factory.CreateEmployeeAsync("dup-alice@example.com", "Alice");

        await Should.ThrowAsync<Microsoft.EntityFrameworkCore.DbUpdateException>(
            () => _factory.CreateEmployeeAsync("Dup-Alice@Example.com", "Alice2"));
    }
}
