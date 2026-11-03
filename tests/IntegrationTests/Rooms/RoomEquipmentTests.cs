using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Rooms;

public sealed class RoomEquipmentTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task AuthenticateAsAsync(EmployeeRole role)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, role.ToString(), role, sub);
        Authenticate(TestJwt.Create(sub, email));
    }

    private static string NewCode() => $"eq-{Guid.NewGuid():N}";

    // 以下 helper 都假設目前已是 Admin
    private async Task<Guid> CreateRoomAsync()
    {
        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/rooms", new { name = $"Room-{Guid.NewGuid():N}", capacity = 8 });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateEquipmentAsync(string code, string name)
    {
        HttpResponseMessage response = await HttpClient.PostAsJsonAsync("/equipment", new { code, name });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> SetEquipmentAsync(Guid roomId, params string[] codes) =>
        HttpClient.PutAsJsonAsync($"/rooms/{roomId}/equipment", new { codes });

    private async Task<string[]> GetRoomEquipmentCodesAsync(Guid roomId)
    {
        JsonElement room = await HttpClient.GetFromJsonAsync<JsonElement>($"/rooms/{roomId}");
        return room.GetProperty("equipment").EnumerateArray().Select(e => e.GetProperty("code").GetString()!).Order().ToArray();
    }

    [Fact]
    public async Task 還有Room在用的Equipment不能刪_回409()
    {
        // 範例 9.5
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();
        string code = NewCode();
        Guid equipmentId = await CreateEquipmentAsync(code, "投影機");
        (await SetEquipmentAsync(roomId, code)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"/equipment/{equipmentId}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Room不再使用Equipment後_可以刪除()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();
        string code = NewCode();
        Guid equipmentId = await CreateEquipmentAsync(code, "白板");
        (await SetEquipmentAsync(roomId, code)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SetEquipmentAsync(roomId)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"/equipment/{equipmentId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Admin設定Equipment後_查單一Room和列出Room都看得到代碼和名稱()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();
        string code = NewCode();
        await CreateEquipmentAsync(code, "投影機");
        (await SetEquipmentAsync(roomId, code)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await AuthenticateAsAsync(EmployeeRole.Employee);
        JsonElement single = await HttpClient.GetFromJsonAsync<JsonElement>($"/rooms/{roomId}");
        JsonElement fromList = (await HttpClient.GetFromJsonAsync<JsonElement>("/rooms"))
            .EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == roomId);

        foreach (JsonElement room in new[] { single, fromList })
        {
            JsonElement item = room.GetProperty("equipment").EnumerateArray().Single();
            item.GetProperty("code").GetString().ShouldBe(code);
            item.GetProperty("name").GetString().ShouldBe("投影機");
        }
    }

    [Fact]
    public async Task 再設定一次會整組取代_空清單會清掉()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();
        string a = NewCode();
        string b = NewCode();
        await CreateEquipmentAsync(a, "投影機");
        await CreateEquipmentAsync(b, "白板");

        (await SetEquipmentAsync(roomId, a)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SetEquipmentAsync(roomId, b)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetRoomEquipmentCodesAsync(roomId)).ShouldBe([b]);

        (await SetEquipmentAsync(roomId)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await GetRoomEquipmentCodesAsync(roomId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task 指定不存在的Equipment代碼_回422並指出是哪些代碼()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();
        string good = NewCode();
        string missing = NewCode();
        await CreateEquipmentAsync(good, "投影機");

        HttpResponseMessage response = await SetEquipmentAsync(roomId, good, missing);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync()).ShouldContain(missing);
        (await GetRoomEquipmentCodesAsync(roomId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task 一般Employee設定Room的Equipment_回403()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();

        await AuthenticateAsAsync(EmployeeRole.Employee);
        HttpResponseMessage response = await SetEquipmentAsync(roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task 設定不存在的Room的Equipment_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await SetEquipmentAsync(Guid.NewGuid());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 設定Room的Equipment時codes為null_回400()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        Guid roomId = await CreateRoomAsync();

        HttpResponseMessage response = await HttpClient.PutAsJsonAsync($"/rooms/{roomId}/equipment", new { codes = (string[]?)null });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
