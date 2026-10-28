using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IntegrationTests.Rooms;

public sealed class ListRoomsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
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
    public async Task Admin新增兩間Room後_Employee列出Room可看到兩間的名稱_Capacity且啟用中()
    {
        string nameA = UniqueName();
        string nameB = UniqueName();
        await AuthenticateAsAsync(EmployeeRole.Admin);
        (await HttpClient.PostAsJsonAsync("/rooms", new { name = nameA, capacity = 4 })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await HttpClient.PostAsJsonAsync("/rooms", new { name = nameB, capacity = 10 })).StatusCode.ShouldBe(HttpStatusCode.Created);

        await AuthenticateAsAsync(EmployeeRole.Employee);
        HttpResponseMessage response = await HttpClient.GetAsync("/rooms");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] rooms = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        JsonElement a = rooms.Single(r => r.GetProperty("name").GetString() == nameA);
        a.GetProperty("capacity").GetInt32().ShouldBe(4);
        a.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        JsonElement b = rooms.Single(r => r.GetProperty("name").GetString() == nameB);
        b.GetProperty("capacity").GetInt32().ShouldBe(10);
        b.GetProperty("isActive").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task 沒有任何Room時_回傳空清單()
    {
        // 整合測試共用同一個 DB，這裡先清空 Room
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // bookings 對 rooms 的 FK 是 Restrict，要先清 bookings（idempotency_keys 隨 booking cascade）
            await dbContext.Set<Booking>().ExecuteDeleteAsync();
            await dbContext.Set<Room>().ExecuteDeleteAsync();
        }
        await AuthenticateAsAsync(EmployeeRole.Employee);

        HttpResponseMessage response = await HttpClient.GetAsync("/rooms");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength().ShouldBe(0);
    }
}
