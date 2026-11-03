using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Equipment;

public sealed class EquipmentTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task AuthenticateAsAsync(EmployeeRole role)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "測試員工", role, sub);
        Authenticate(TestJwt.Create(sub, email));
    }

    private static string NewCode() => $"eq-{Guid.NewGuid():N}";

    private async Task<Guid> AdminCreateAsync(string code, string name)
    {
        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/equipment", new { code, name });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("id").GetGuid();
    }

    private async Task<List<JsonElement>> ListAsync()
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/equipment");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
    }

    [Fact]
    public async Task Admin新增Equipment後_Employee列出看得到代碼和名稱()
    {
        string code = NewCode();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        await AdminCreateAsync(code, "投影機");

        await AuthenticateAsAsync(EmployeeRole.Employee);
        List<JsonElement> items = await ListAsync();

        JsonElement item = items.Single(i => i.GetProperty("code").GetString() == code);
        item.GetProperty("name").GetString().ShouldBe("投影機");
    }

    [Fact]
    public async Task 新增時代碼重複_回409()
    {
        string code = NewCode();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        await AdminCreateAsync(code, "白板");

        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/equipment", new { code, name = "另一個白板" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Admin修改名稱後_列出時是新名稱()
    {
        string code = NewCode();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid id = await AdminCreateAsync(code, "視訊設備");

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/equipment/{id}", new { name = "視訊會議設備" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        List<JsonElement> items = await ListAsync();
        items.Single(i => i.GetProperty("code").GetString() == code)
            .GetProperty("name").GetString().ShouldBe("視訊會議設備");
    }

    [Fact]
    public async Task 修改不存在的Equipment_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/equipment/{Guid.NewGuid()}", new { name = "x" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Admin刪除Equipment後_列出時不再出現()
    {
        string code = NewCode();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid id = await AdminCreateAsync(code, "投影機");

        HttpResponseMessage response = await HttpClient.DeleteAsync($"/equipment/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        List<JsonElement> items = await ListAsync();
        items.ShouldNotContain(i => i.GetProperty("code").GetString() == code);
    }

    [Fact]
    public async Task 刪除不存在的Equipment_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"/equipment/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 一般Employee新增_修改_刪除Equipment_都回403()
    {
        // 範例 10.3 / 9.4：只有 Admin 能維護 Equipment
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid id = await AdminCreateAsync(NewCode(), "投影機");

        await AuthenticateAsAsync(EmployeeRole.Employee);

        (await HttpClient.PostAsJsonAsync("/equipment", new { code = NewCode(), name = "白板" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await HttpClient.PutAsJsonAsync($"/equipment/{id}", new { name = "改名" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await HttpClient.DeleteAsync($"/equipment/{id}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task 新增時代碼或名稱空白_回400()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        (await HttpClient.PostAsJsonAsync("/equipment", new { code = " ", name = "白板" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await HttpClient.PostAsJsonAsync("/equipment", new { code = NewCode(), name = "" }))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 修改時名稱空白_回400()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid id = await AdminCreateAsync(NewCode(), "投影機");

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/equipment/{id}", new { name = " " });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
