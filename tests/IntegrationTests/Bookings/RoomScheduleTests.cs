using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

public sealed class RoomScheduleTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    // 2026-11-03 Asia/Taipei 10:00 = 02:00Z
    private static readonly DateTime TaipeiTenAm = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 只列出ActiveBooking_排除已取消與已釋放_並依開始時間排序()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync("Alice");
        await InsertBookingAsync(roomId, organizerId, "午會", TaipeiTenAm.AddHours(3), TaipeiTenAm.AddHours(4), "checked_in");
        await InsertBookingAsync(roomId, organizerId, "週會", TaipeiTenAm, TaipeiTenAm.AddHours(1), "confirmed");
        await InsertBookingAsync(roomId, organizerId, "取消的", TaipeiTenAm.AddHours(1), TaipeiTenAm.AddHours(2), "cancelled");
        await InsertBookingAsync(roomId, organizerId, "釋放的", TaipeiTenAm.AddHours(2), TaipeiTenAm.AddHours(3), "released");
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?date=2026-11-03");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] items = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        items.Select(i => i.GetProperty("subject").GetString()).ShouldBe(["週會", "午會"]);
        items[0].GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Alice");
        items[0].GetProperty("status").GetString().ShouldBe("Confirmed");
        items[1].GetProperty("status").GetString().ShouldBe("CheckedIn");
        items[0].GetProperty("period").GetProperty("start").GetDateTime().ToUniversalTime().ShouldBe(TaipeiTenAm);
        items[0].GetProperty("period").GetProperty("end").GetDateTime().ToUniversalTime().ShouldBe(TaipeiTenAm.AddHours(1));
    }

    [Fact]
    public async Task 查看不存在的Room_回傳404()
    {
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{Guid.NewGuid()}/schedule?date=2026-11-03");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 日期以AsiaTaipei為準_跨UTC日界的Booking歸在台北那一天()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync("Alice");
        // 台北 11-03 的區間 = UTC 11-02 16:00 到 11-03 16:00
        DateTime taipeiDayStart = new(2026, 11, 2, 16, 0, 0, DateTimeKind.Utc);
        await InsertBookingAsync(roomId, organizerId, "凌晨", taipeiDayStart.AddMinutes(30), taipeiDayStart.AddMinutes(60), "confirmed");
        await InsertBookingAsync(roomId, organizerId, "跨日", taipeiDayStart.AddHours(24).AddMinutes(-30), taipeiDayStart.AddHours(24).AddMinutes(30), "confirmed");
        await InsertBookingAsync(roomId, organizerId, "前一天", taipeiDayStart.AddMinutes(-60), taipeiDayStart, "confirmed");
        await InsertBookingAsync(roomId, organizerId, "隔天", taipeiDayStart.AddHours(25), taipeiDayStart.AddHours(26), "confirmed");
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?date=2026-11-03");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] items = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        items.Select(i => i.GetProperty("subject").GetString()).ShouldBe(["凌晨", "跨日"]);
    }

    private async Task AuthenticateAsEmployeeAsync()
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Viewer", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));
    }

    private async Task<(Guid RoomId, Guid OrganizerId)> CreateRoomAndEmployeeAsync(string displayName)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var room = new Room(Guid.NewGuid(), $"Room-{Guid.NewGuid():N}", 10, DateTime.UtcNow);
        dbContext.Rooms.Add(room);
        var employee = new Employee(
            Guid.NewGuid(), $"{Guid.NewGuid():N}@example.com", displayName, EmployeeRole.Employee, null, DateTime.UtcNow);
        dbContext.Employees.Add(employee);
        await dbContext.SaveChangesAsync();

        return (room.Id, employee.Id);
    }

    /// <summary>直接寫 DB 準備各種狀態的 Booking（建立端點尚未存在）。</summary>
    private async Task InsertBookingAsync(
        Guid roomId, Guid organizerId, string subject, DateTime start, DateTime end, string status)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        DateTime? checkedInAt = status == "checked_in" ? start : null;
        DateTime? cancelledAt = status == "cancelled" ? start : null;
        Guid? cancelledBy = status == "cancelled" ? organizerId : null;
        DateTime? releasedAt = status == "released" ? start : null;

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.bookings
                (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at,
                 checked_in_at, cancelled_at, cancelled_by, released_at)
            VALUES
                ({Guid.NewGuid()}, {roomId}, {organizerId}, {subject}, 2,
                 tstzrange({start}, {end}, '[)'), {status}, {DateTime.UtcNow},
                 {checkedInAt}, {cancelledAt}, {cancelledBy}, {releasedAt})
            """);
    }
}
