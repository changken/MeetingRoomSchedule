using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Rooms;

public sealed class RoomCatalogTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task AuthenticateAsAsync(EmployeeRole role)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, role.ToString(), role, sub);
        Authenticate(TestJwt.Create(sub, email));
    }

    private static string UniqueName() => $"Room-{Guid.NewGuid():N}";

    [Fact]
    public async Task 一般Employee新增Room_回403()
    {
        // 範例 9.4
        await AuthenticateAsAsync(EmployeeRole.Employee);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/rooms", new { name = UniqueName(), capacity = 8 });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin新增Room後_Employee可查到名稱_Capacity且啟用中()
    {
        string name = UniqueName();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        HttpResponseMessage created = await HttpClient.PostAsJsonAsync("/rooms", new { name, capacity = 8 });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        Guid id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await AuthenticateAsAsync(EmployeeRole.Employee);
        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(id);
        body.GetProperty("name").GetString().ShouldBe(name);
        body.GetProperty("capacity").GetInt32().ShouldBe(8);
        body.GetProperty("isActive").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task 新增Room時名稱和既有的Room重複_回409()
    {
        string name = UniqueName();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        (await HttpClient.PostAsJsonAsync("/rooms", new { name, capacity = 8 })).StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/rooms", new { name, capacity = 4 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Theory]
    [InlineData("", 8)]
    [InlineData("   ", 8)]
    [InlineData("有名字", 0)]
    [InlineData("有名字", -3)]
    public async Task 新增Room時名稱空白或Capacity不是正整數_回400(string name, int capacity)
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/rooms", new { name, capacity });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 查詢不存在的Room_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Employee);

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<Guid> CreateRoomAsAdminAsync(string name, int capacity)
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        HttpResponseMessage created = await HttpClient.PostAsJsonAsync("/rooms", new { name, capacity });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Admin調降Capacity後再查Room_拿到新值()
    {
        // 範例 6.6 前半
        Guid id = await CreateRoomAsAdminAsync(UniqueName(), 10);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name = UniqueName(), capacity = 4 });
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement body = await (await HttpClient.GetAsync($"/rooms/{id}")).Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("capacity").GetInt32().ShouldBe(4);
    }

    [Fact]
    public async Task Admin修改名稱後再查Room_拿到新名稱()
    {
        Guid id = await CreateRoomAsAdminAsync(UniqueName(), 10);
        string newName = UniqueName();

        (await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name = newName, capacity = 10 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        JsonElement body = await (await HttpClient.GetAsync($"/rooms/{id}")).Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("name").GetString().ShouldBe(newName);
    }

    [Fact]
    public async Task 修改Room時名稱和其他Room重複_回409()
    {
        string other = UniqueName();
        await CreateRoomAsAdminAsync(other, 6);
        Guid id = await CreateRoomAsAdminAsync(UniqueName(), 10);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name = other, capacity = 10 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task 修改Room時名稱改成自己原本的名稱_不算重複()
    {
        string name = UniqueName();
        Guid id = await CreateRoomAsAdminAsync(name, 10);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name, capacity = 5 });

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("", 8)]
    [InlineData("   ", 8)]
    [InlineData("有名字", 0)]
    [InlineData("有名字", -3)]
    public async Task 修改Room時名稱空白或Capacity不是正整數_回400(string name, int capacity)
    {
        Guid id = await CreateRoomAsAdminAsync(UniqueName(), 10);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name, capacity });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 一般Employee修改Room_回403()
    {
        Guid id = await CreateRoomAsAdminAsync(UniqueName(), 10);
        await AuthenticateAsAsync(EmployeeRole.Employee);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{id}", new { name = UniqueName(), capacity = 5 });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task 修改不存在的Room_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{Guid.NewGuid()}", new { name = UniqueName(), capacity = 5 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
