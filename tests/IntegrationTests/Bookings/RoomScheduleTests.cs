using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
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
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm.AddHours(3), TaipeiTenAm.AddHours(4), BookingStatus.CheckedIn, "午會");
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm, TaipeiTenAm.AddHours(1), BookingStatus.Confirmed, "週會");
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm.AddHours(1), TaipeiTenAm.AddHours(2), BookingStatus.Cancelled, "取消的");
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm.AddHours(2), TaipeiTenAm.AddHours(3), BookingStatus.Released, "釋放的");
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?date=2026-11-03");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] items = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        items.Select(i => i.GetProperty("subject").GetString()).ShouldBe(["週會", "午會"]);
        items[0].GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Alice");
        items[0].GetProperty("status").GetString().ShouldBe("confirmed");
        items[1].GetProperty("status").GetString().ShouldBe("checked_in");
        items[0].GetProperty("period").GetProperty("start").GetDateTime().ToUniversalTime().ShouldBe(TaipeiTenAm);
        items[0].GetProperty("period").GetProperty("end").GetDateTime().ToUniversalTime().ShouldBe(TaipeiTenAm.AddHours(1));
        // 時間格式與建立、改期一致（DateTimeOffset，帶 +00:00 位移）
        items[0].GetProperty("period").GetProperty("start").GetString().ShouldEndWith("+00:00");
        items[0].GetProperty("period").GetProperty("end").GetString().ShouldEndWith("+00:00");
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
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        // 台北 11-03 的區間 = UTC 11-02 16:00 到 11-03 16:00
        DateTime taipeiDayStart = new(2026, 11, 2, 16, 0, 0, DateTimeKind.Utc);
        await _factory.InsertBookingAsync(roomId, organizerId, taipeiDayStart.AddMinutes(30), taipeiDayStart.AddMinutes(60), BookingStatus.Confirmed, "凌晨");
        await _factory.InsertBookingAsync(roomId, organizerId, taipeiDayStart.AddHours(24).AddMinutes(-30), taipeiDayStart.AddHours(24).AddMinutes(30), BookingStatus.Confirmed, "跨日");
        await _factory.InsertBookingAsync(roomId, organizerId, taipeiDayStart.AddMinutes(-60), taipeiDayStart, BookingStatus.Confirmed, "前一天");
        await _factory.InsertBookingAsync(roomId, organizerId, taipeiDayStart.AddHours(25), taipeiDayStart.AddHours(26), BookingStatus.Confirmed, "隔天");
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
}
