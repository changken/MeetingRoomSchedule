using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

public sealed class MyBookingsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Ten = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 我的預約包含所有狀態_已取消的附上取消者與原因()
    {
        (Employee carol, string token) = await _factory.CreateEmployeeAndTokenAsync("Carol");
        (Employee dave, _) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        Room room = await _factory.CreateRoomAsync();
        await _factory.InsertBookingAsync(room.Id, carol.Id, Ten, Ten.AddHours(1), subject: "確認");
        await _factory.InsertBookingAsync(room.Id, carol.Id, Ten.AddDays(1), Ten.AddDays(1).AddHours(1),
            BookingStatus.CheckedIn, "已報到");
        await _factory.InsertBookingAsync(room.Id, carol.Id, Ten.AddDays(2), Ten.AddDays(2).AddHours(1),
            BookingStatus.Cancelled, "已取消", dave.Id, "會議室維修");
        await _factory.InsertBookingAsync(room.Id, carol.Id, Ten.AddDays(3), Ten.AddDays(3).AddHours(1),
            BookingStatus.Released, "已釋放");
        Authenticate(token);

        HttpResponseMessage response = await HttpClient.GetAsync("/bookings/mine");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement[] items = body.GetProperty("items").EnumerateArray().ToArray();
        items.Select(i => i.GetProperty("status").GetString())
            .ShouldBe(["released", "cancelled", "checked_in", "confirmed"]);

        JsonElement cancelled = items[1];
        cancelled.GetProperty("cancellation").GetProperty("cancelledBy").GetProperty("displayName").GetString().ShouldBe("Dave");
        cancelled.GetProperty("cancellation").GetProperty("reason").GetString().ShouldBe("會議室維修");
        cancelled.GetProperty("room").GetProperty("name").GetString().ShouldBe(room.Name);
        cancelled.GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Carol");
        cancelled.GetProperty("subject").GetString().ShouldBe("已取消");
        cancelled.GetProperty("expectedAttendees").GetInt32().ShouldBe(2);
        cancelled.GetProperty("start").GetDateTime().ToUniversalTime().ShouldBe(Ten.AddDays(2));
        cancelled.GetProperty("end").GetDateTime().ToUniversalTime().ShouldBe(Ten.AddDays(2).AddHours(1));
        // 時間格式與建立、改期一致（DateTimeOffset，帶 +00:00 位移）
        cancelled.GetProperty("start").GetString().ShouldEndWith("+00:00");
        cancelled.GetProperty("end").GetString().ShouldEndWith("+00:00");
        cancelled.GetProperty("cancellation").GetProperty("cancelledAt").GetString().ShouldEndWith("+00:00");
        items[0].GetProperty("cancellation").ValueKind.ShouldBe(JsonValueKind.Null);
        items[3].GetProperty("cancellation").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task 只列出自己擔任Organizer的預約()
    {
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Room room = await _factory.CreateRoomAsync();
        await _factory.InsertBookingAsync(room.Id, alice.Id, Ten, Ten.AddHours(1), subject: "Alice 的");
        await _factory.InsertBookingAsync(room.Id, bob.Id, Ten.AddHours(2), Ten.AddHours(3), subject: "Bob 的");
        Authenticate(aliceToken);

        JsonElement body = await (await HttpClient.GetAsync("/bookings/mine")).Content.ReadFromJsonAsync<JsonElement>();

        body.GetProperty("totalCount").GetInt32().ShouldBe(1);
        body.GetProperty("items").EnumerateArray().Single().GetProperty("subject").GetString().ShouldBe("Alice 的");
    }

    [Fact]
    public async Task 支援分頁並依開始時間由新到舊排序()
    {
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Room room = await _factory.CreateRoomAsync();
        for (int i = 0; i < 5; i++)
        {
            await _factory.InsertBookingAsync(room.Id, alice.Id, Ten.AddDays(i), Ten.AddDays(i).AddHours(1), subject: $"第{i}場");
        }

        Authenticate(token);

        JsonElement page2 = await (await HttpClient.GetAsync("/bookings/mine?page=2&pageSize=2")).Content.ReadFromJsonAsync<JsonElement>();

        page2.GetProperty("page").GetInt32().ShouldBe(2);
        page2.GetProperty("pageSize").GetInt32().ShouldBe(2);
        page2.GetProperty("totalCount").GetInt32().ShouldBe(5);
        page2.GetProperty("hasNextPage").GetBoolean().ShouldBeTrue();
        page2.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("subject").GetString())
            .ShouldBe(["第2場", "第1場"]);
    }

    [Fact]
    public async Task 分頁參數不合法回400()
    {
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Authenticate(token);

        (await HttpClient.GetAsync("/bookings/mine?page=0")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await HttpClient.GetAsync("/bookings/mine?pageSize=101")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 沒有登入回401()
    {
        (await HttpClient.GetAsync("/bookings/mine")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
