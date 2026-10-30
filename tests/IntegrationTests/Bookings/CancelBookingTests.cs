using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.Bookings;

/// <summary>範例 5.1–5.6：POST /bookings/{id}/cancel。</summary>
public sealed class CancelBookingTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    // 範例 5.1 的 Booking：11-02 09:00–10:00 Asia/Taipei
    private static readonly DateTime NineAm = new DateTimeOffset(2026, 11, 2, 9, 0, 0, Taipei).UtcDateTime;

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static DateTime At(int hour, int minute, int second = 0) =>
        new DateTimeOffset(2026, 11, 2, hour, minute, second, Taipei).UtcDateTime;

    private static async Task<HttpResponseMessage> PostCancelAsync(
        HttpClient httpClient, string? token, Guid bookingId, string? reason = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/bookings/{bookingId}/cancel")
        {
            Content = JsonContent.Create(new { reason })
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await httpClient.SendAsync(request);
    }

    private async Task<Booking> GetBookingAsync(Guid bookingId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().AsNoTracking().SingleAsync(b => b.Id == bookingId);
    }

    [Fact]
    public async Task 開始後寬限時間內取消_成功且時段立即釋出()
    {
        // 範例 5.1：現在 09:05，Alice 取消 09:00–10:00 的預約，之後 09:15 起的時段馬上可以被預約
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, NineAm, NineAm.AddHours(1));
        _factory.Clock.SetUtcNow(At(9, 5));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, aliceToken, bookingId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(bookingId);
        body.GetProperty("status").GetString().ShouldBe("cancelled");
        body.GetProperty("room").GetProperty("id").GetGuid().ShouldBe(roomId);
        body.GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Alice");
        body.GetProperty("cancellation").GetProperty("cancelledBy").GetProperty("displayName").GetString().ShouldBe("Alice");
        // 時間格式與建立、改期一致（DateTimeOffset，帶 +00:00 位移）
        body.GetProperty("start").GetString().ShouldEndWith("+00:00");
        body.GetProperty("end").GetString().ShouldEndWith("+00:00");

        Booking saved = await GetBookingAsync(bookingId);
        saved.Status.ShouldBe(BookingStatus.Cancelled);
        saved.CancelledAt.ShouldBe(At(9, 5));
        saved.CancelledBy.ShouldBe(alice.Id);

        // 時段立即釋出：Bob 預約 09:15–10:00 成功
        HttpResponseMessage rebook = await HttpClient.PostBookingAsync(
            bobToken, roomId, new DateTimeOffset(At(9, 15), TimeSpan.Zero), new DateTimeOffset(At(10, 0), TimeSpan.Zero));
        rebook.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 已報到的預約不能取消_回傳409()
    {
        // 範例 5.2
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, NineAm, NineAm.AddHours(1), BookingStatus.CheckedIn);
        _factory.Clock.SetUtcNow(At(9, 5));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, token, bookingId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("已報到的預約不能取消");
        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.CheckedIn);
    }

    [Fact]
    public async Task Employee不能取消別人的預約_回傳403()
    {
        // 範例 5.3
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, bob.Id, NineAm, NineAm.AddHours(1));
        _factory.Clock.SetUtcNow(At(8, 0));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, aliceToken, bookingId, "想取消");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task Admin代取消別人的預約_未填原因回400_填原因後成功並記錄取消者與原因()
    {
        // 範例 5.4
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (Employee dave, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        Guid bookingId = await _factory.InsertBookingAsync(roomId, bob.Id, NineAm, NineAm.AddHours(1));
        _factory.Clock.SetUtcNow(At(8, 0));

        HttpResponseMessage noReason = await PostCancelAsync(HttpClient, daveToken, bookingId);
        HttpResponseMessage blankReason = await PostCancelAsync(HttpClient, daveToken, bookingId, "   ");
        noReason.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        blankReason.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.Confirmed);

        HttpResponseMessage response = await PostCancelAsync(HttpClient, daveToken, bookingId, "會議室維修");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("cancellation").GetProperty("cancelledBy").GetProperty("displayName").GetString().ShouldBe("Dave");
        body.GetProperty("cancellation").GetProperty("reason").GetString().ShouldBe("會議室維修");

        Booking saved = await GetBookingAsync(bookingId);
        saved.Status.ShouldBe(BookingStatus.Cancelled);
        saved.CancelledBy.ShouldBe(dave.Id);
        saved.CancelReason.ShouldBe("會議室維修");
    }

    [Fact]
    public async Task Organizer取消自己的預約_原因選填_不填也能成功()
    {
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, NineAm, NineAm.AddHours(1));
        _factory.Clock.SetUtcNow(At(8, 0));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, token, bookingId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Booking saved = await GetBookingAsync(bookingId);
        saved.Status.ShouldBe(BookingStatus.Cancelled);
        saved.CancelReason.ShouldBeNull();
    }

    [Theory]
    [InlineData(BookingStatus.Released, "released")]
    [InlineData(BookingStatus.Cancelled, "cancelled")]
    public async Task 已經不是Confirmed的預約不能取消_回傳409並附上目前狀態(BookingStatus status, string expected)
    {
        // 範例 5.5
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, NineAm, NineAm.AddHours(1), status);
        _factory.Clock.SetUtcNow(At(9, 5));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, token, bookingId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("currentStatus").GetString().ShouldBe(expected);
        (await GetBookingAsync(bookingId)).Status.ShouldBe(status);
    }

    [Fact]
    public async Task 過了報到截止排程還沒釋放時取消_先釋放再回409_狀態是Released()
    {
        // 範例 5.6：現在 09:15:20，背景排程還沒執行
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, NineAm, NineAm.AddHours(1));
        _factory.Clock.SetUtcNow(At(9, 15, 20));

        HttpResponseMessage response = await PostCancelAsync(HttpClient, token, bookingId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("預約已被釋放");
        Booking saved = await GetBookingAsync(bookingId);
        saved.Status.ShouldBe(BookingStatus.Released);
        saved.CancelledAt.ShouldBeNull();
    }

    [Fact]
    public async Task 取消不存在的預約_回傳404()
    {
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await PostCancelAsync(HttpClient, token, Guid.NewGuid());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
