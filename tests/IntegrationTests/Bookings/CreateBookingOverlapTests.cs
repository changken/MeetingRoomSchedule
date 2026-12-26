using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.Bookings;

/// <summary>範例 2.1–2.5：建立 Booking 的時段重疊防護（只靠 DB exclusion constraint，ADR 0001）。</summary>
public sealed class CreateBookingOverlapTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 與既有Booking重疊_回傳409並附上衝突的Booking()
    {
        // 範例 2.1：Bob 已預約 B 10:00–11:00「面試」，Alice 預約 10:30–11:30
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (await HttpClient.PostBookingAsync(bobToken, roomId, ExampleStart, ExampleEnd, "面試"))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            aliceToken, roomId, ExampleStart.AddMinutes(30), ExampleEnd.AddMinutes(30), "週會");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement conflict = body.GetProperty("conflictingBooking");
        conflict.GetProperty("start").GetDateTimeOffset().ShouldBe(ExampleStart);
        conflict.GetProperty("end").GetDateTimeOffset().ShouldBe(ExampleEnd);
        conflict.GetProperty("subject").GetString().ShouldBe("面試");
        conflict.GetProperty("organizer").GetProperty("id").GetGuid().ShouldBe(bob.Id);
        conflict.GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Bob");
        (await CountActiveBookingsAsync(roomId)).ShouldBe(1);
    }

    [Fact]
    public async Task 時段相接不算重疊()
    {
        // 範例 2.2：既有 10:00–11:00，新的 11:00–12:00
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (await HttpClient.PostBookingAsync(token, roomId, ExampleStart, ExampleEnd))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            token, roomId, ExampleEnd, ExampleEnd.AddHours(1));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await CountActiveBookingsAsync(roomId)).ShouldBe(2);
    }

    [Fact]
    public async Task 不同Room的同一時段互不影響()
    {
        // 範例 2.3
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync();
        Guid roomC = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (await HttpClient.PostBookingAsync(token, roomB, ExampleStart, ExampleEnd))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(token, roomC, ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled)]
    [InlineData(BookingStatus.Released)]
    public async Task 已取消或已釋放的Booking不佔位(BookingStatus status)
    {
        // 範例 2.4
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (Employee dave, _) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        bool cancelled = status == BookingStatus.Cancelled;
        await _factory.InsertBookingAsync(
            roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, status, "面試",
            cancelledBy: cancelled ? dave.Id : null,
            cancelReason: cancelled ? "會議室維修" : null);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(aliceToken, roomId, ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 兩人並行預約同一格_只有一人成功_另一人收到409_DB只有一筆Active()
    {
        // 範例 2.5。只送一組不一定撞得到同時寫入，所以換新的 Room 重複多輪：
        // 寫入沒有排隊時兩個交易會 deadlock（40P01），輸家拿到 500 而不是 409
        _factory.Clock.SetUtcNow(ExampleNow);
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");

        for (int round = 0; round < 20; round++)
        {
            Guid roomId = await _factory.CreateBookableRoomAsync();

            HttpResponseMessage[] responses = await Task.WhenAll(
                HttpClient.PostBookingAsync(aliceToken, roomId, ExampleStart, ExampleEnd, "A 的會"),
                HttpClient.PostBookingAsync(bobToken, roomId, ExampleStart, ExampleEnd, "B 的會"));

            string statuses = string.Join('+', responses.Select(r => (int)r.StatusCode).Order());
            statuses.ShouldBe(
                "201+409",
                $"第 {round} 輪：{await responses[0].Content.ReadAsStringAsync()} {await responses[1].Content.ReadAsStringAsync()}");
            HttpResponseMessage winner = responses.Single(r => r.StatusCode == HttpStatusCode.Created);
            HttpResponseMessage loser = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            Guid winnerId = (await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            JsonElement body = await loser.Content.ReadFromJsonAsync<JsonElement>();
            body.GetProperty("conflictingBooking").GetProperty("id").GetGuid().ShouldBe(winnerId);
            (await CountActiveBookingsAsync(roomId)).ShouldBe(1);
        }
    }

    private async Task<int> CountActiveBookingsAsync(Guid roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().CountAsync(b =>
            b.RoomId == roomId && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.CheckedIn));
    }
}
