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

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?from=2026-11-03&to=2026-11-04");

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

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{Guid.NewGuid()}/schedule?from=2026-11-03&to=2026-11-04");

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

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?from=2026-11-03&to=2026-11-04");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement[] items = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToArray();
        items.Select(i => i.GetProperty("subject").GetString()).ShouldBe(["凌晨", "跨日"]);
    }

    [Fact]
    public async Task 跨台北日界的Booking在相鄰的兩個日期範圍都會列出()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        // 台北 11-03 23:30 到 11-04 00:30
        DateTime start = new(2026, 11, 3, 15, 30, 0, DateTimeKind.Utc);
        await _factory.InsertBookingAsync(roomId, organizerId, start, start.AddHours(1), subject: "跨日");
        await AuthenticateAsEmployeeAsync();

        (await GetSubjectsAsync(roomId, "from=2026-11-03&to=2026-11-04")).ShouldBe(["跨日"]);
        (await GetSubjectsAsync(roomId, "from=2026-11-04&to=2026-11-05")).ShouldBe(["跨日"]);
    }

    [Fact]
    public async Task 日期範圍是半開區間_在to開始的不列_在from之前結束的不列()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        // 台北 11-03 00:00 和 11-05 00:00
        DateTime from = new(2026, 11, 2, 16, 0, 0, DateTimeKind.Utc);
        DateTime to = from.AddDays(2);
        await _factory.InsertBookingAsync(roomId, organizerId, from.AddHours(-1), from, subject: "在 from 結束");
        await _factory.InsertBookingAsync(roomId, organizerId, from, from.AddHours(1), subject: "在 from 開始");
        await _factory.InsertBookingAsync(roomId, organizerId, to.AddHours(-1), to, subject: "在 to 結束");
        await _factory.InsertBookingAsync(roomId, organizerId, to, to.AddHours(1), subject: "在 to 開始");
        await AuthenticateAsEmployeeAsync();

        (await GetSubjectsAsync(roomId, "from=2026-11-03&to=2026-11-05")).ShouldBe(["在 from 開始", "在 to 結束"]);
    }

    [Fact]
    public async Task 跨月的一週一次列出兩個月的Booking()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm.AddDays(-4), TaipeiTenAm.AddDays(-4).AddHours(1), subject: "十月");
        await _factory.InsertBookingAsync(roomId, organizerId, TaipeiTenAm.AddDays(-2), TaipeiTenAm.AddDays(-2).AddHours(1), subject: "十一月");
        await AuthenticateAsEmployeeAsync();

        // 包含 11/1 的那一週（週一 10/26 到下週一 11/2）
        (await GetSubjectsAsync(roomId, "from=2026-10-26&to=2026-11-02")).ShouldBe(["十月", "十一月"]);
    }

    [Fact]
    public async Task 日期範圍剛好31天可以查詢()
    {
        (Guid roomId, _) = await _factory.CreateRoomAndEmployeeAsync();
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?from=2026-11-01&to=2026-12-02");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("", "from 和 to 都是必填")]
    [InlineData("from=2026-11-03", "from 和 to 都是必填")]
    [InlineData("to=2026-11-04", "from 和 to 都是必填")]
    [InlineData("date=2026-11-03", "from 和 to 都是必填")]
    [InlineData("from=2026-11-03&to=2026-11-03", "from 必須早於 to")]
    [InlineData("from=2026-11-04&to=2026-11-03", "from 必須早於 to")]
    [InlineData("from=2026-11-01&to=2026-12-03", "日期範圍最長 31 天")]
    public async Task 日期範圍不合法回400(string queryString, string detail)
    {
        (Guid roomId, _) = await _factory.CreateRoomAndEmployeeAsync();
        await AuthenticateAsEmployeeAsync();

        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?{queryString}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().ShouldBe(detail);
    }

    private async Task<string?[]> GetSubjectsAsync(Guid roomId, string queryString)
    {
        HttpResponseMessage response = await HttpClient.GetAsync($"/rooms/{roomId}/schedule?{queryString}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .Select(i => i.GetProperty("subject").GetString())
            .ToArray();
    }

    private async Task AuthenticateAsEmployeeAsync()
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Viewer", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));
    }
}
