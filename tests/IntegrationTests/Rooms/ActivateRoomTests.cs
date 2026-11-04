using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Rooms;

public sealed class ActivateRoomTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task AuthenticateAsAsync(EmployeeRole role)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, role.ToString(), role, sub);
        Authenticate(TestJwt.Create(sub, email));
    }

    private async Task<Guid> CreateRoomAsync()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);
        HttpResponseMessage created = await HttpClient.PostAsJsonAsync("/rooms", new { name = $"Room-{Guid.NewGuid():N}", capacity = 8 });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    // 停用端點由另一張 ticket 實作，這裡直接在 DB 準備一間停用中的 Room
    private async Task DeactivateInDbAsync(Guid roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.ExecuteSqlAsync($"UPDATE meeting.rooms SET is_active = false WHERE id = {roomId}");
    }

    private async Task<bool> IsActiveAsync(Guid roomId)
    {
        JsonElement body = await (await HttpClient.GetAsync($"/rooms/{roomId}")).Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("isActive").GetBoolean();
    }

    [Fact]
    public async Task Admin啟用停用中的Room_成功且Room變為啟用()
    {
        Guid id = await CreateRoomAsync();
        await DeactivateInDbAsync(id);

        HttpResponseMessage response = await HttpClient.PostAsync($"/rooms/{id}/activate", null);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsActiveAsync(id)).ShouldBeTrue();
    }

    [Fact]
    public async Task Admin啟用已啟用的Room_成功且狀態不變()
    {
        Guid id = await CreateRoomAsync();

        HttpResponseMessage response = await HttpClient.PostAsync($"/rooms/{id}/activate", null);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsActiveAsync(id)).ShouldBeTrue();
    }

    [Fact]
    public async Task 一般Employee啟用Room_回403()
    {
        // 範例 10.3
        Guid id = await CreateRoomAsync();
        await DeactivateInDbAsync(id);
        await AuthenticateAsAsync(EmployeeRole.Employee);

        HttpResponseMessage response = await HttpClient.PostAsync($"/rooms/{id}/activate", null);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin啟用不存在的Room_回404()
    {
        await AuthenticateAsAsync(EmployeeRole.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"/rooms/{Guid.NewGuid()}/activate", null);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
