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

/// <summary>範例 7.1、7.2、7.3、8.3：Organizer 在 Check-in Window 內報到。</summary>
public sealed class CheckInBookingTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    // Alice 的 Booking：11-02 10:00–11:00 Asia/Taipei
    private static readonly DateTime Start = new DateTimeOffset(2026, 11, 2, 10, 0, 0, Taipei).UtcDateTime;

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static DateTime At(int hour, int minute, int second = 0) =>
        new DateTimeOffset(2026, 11, 2, hour, minute, second, Taipei).UtcDateTime;

    private async Task<HttpResponseMessage> CheckInAsync(string token, Guid bookingId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/bookings/{bookingId}/check-in");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await HttpClient.SendAsync(request);
    }

    private async Task<(Guid BookingId, string AliceToken)> ArrangeAliceBookingAsync(
        BookingStatus status = BookingStatus.Confirmed)
    {
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid id = await _factory.InsertBookingAsync(roomId, alice.Id, Start, Start.AddHours(1), status);
        return (id, token);
    }

    private async Task<Booking> GetBookingAsync(Guid id)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().AsNoTracking().SingleAsync(b => b.Id == id);
    }

    private static async Task<string> DetailAsync(HttpResponseMessage response)
    {
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("detail").GetString()!;
    }

    [Fact]
    public async Task 時窗開始前一刻報到被拒絕_訊息顯示台北時間的可報到時段()
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(9, 49));

        HttpResponseMessage response = await CheckInAsync(token, id);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await DetailAsync(response)).ShouldContain("09:50–10:15");
        (await GetBookingAsync(id)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task 開始前10分鐘整可以報到_狀態變成CheckedIn並記錄報到時間()
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(9, 50));

        HttpResponseMessage response = await CheckInAsync(token, id);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(id);
        body.GetProperty("status").GetString().ShouldBe("checked_in");
        // 時間格式與建立、改期一致（DateTimeOffset，帶 +00:00 位移）
        body.GetProperty("checkedInAt").GetString().ShouldEndWith("+00:00");
        Booking booking = await GetBookingAsync(id);
        booking.Status.ShouldBe(BookingStatus.CheckedIn);
        booking.CheckedInAt.ShouldBe(At(9, 50));
    }

    [Fact]
    public async Task 截止前最後一秒可以報到()
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(10, 14, 59));

        (await CheckInAsync(token, id)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task 截止時刻整報到被拒絕_訊息為已超過報到時間()
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(10, 15));

        HttpResponseMessage response = await CheckInAsync(token, id);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await DetailAsync(response)).ShouldContain("已超過報到時間");
        (await GetBookingAsync(id)).Status.ShouldNotBe(BookingStatus.CheckedIn);
    }

    [Fact]
    public async Task 其他Employee替Organizer報到回403()
    {
        (Guid id, _) = await ArrangeAliceBookingAsync();
        (_, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        _factory.Clock.SetUtcNow(At(10, 0));

        (await CheckInAsync(bobToken, id)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GetBookingAsync(id)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task Admin替Organizer報到也回403()
    {
        (Guid id, _) = await ArrangeAliceBookingAsync();
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        _factory.Clock.SetUtcNow(At(10, 0));

        (await CheckInAsync(daveToken, id)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GetBookingAsync(id)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task 找不到的Booking回404()
    {
        (_, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(10, 0));

        (await CheckInAsync(token, Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 已被釋放的預約報到回409_預約已被釋放()
    {
        // 範例 8.3：Alice 預約 10:00–11:00，10:15 被釋放；10:20 報到
        (Guid id, string token) = await ArrangeAliceBookingAsync(BookingStatus.Released);
        _factory.Clock.SetUtcNow(At(10, 20));

        HttpResponseMessage response = await CheckInAsync(token, id);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await DetailAsync(response)).ShouldContain("預約已被釋放");
        (await GetBookingAsync(id)).Status.ShouldBe(BookingStatus.Released);
    }

    [Fact]
    public async Task 已逾時但排程尚未釋放的預約報到_被拒絕且狀態不變成CheckedIn()
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync();
        _factory.Clock.SetUtcNow(At(10, 20));

        (await CheckInAsync(token, id)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await GetBookingAsync(id)).Status.ShouldNotBe(BookingStatus.CheckedIn);
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled, "cancelled")]
    [InlineData(BookingStatus.CheckedIn, "checked_in")]
    public async Task 已取消或已報到的預約報到回409_附上目前狀態(BookingStatus status, string expectedText)
    {
        (Guid id, string token) = await ArrangeAliceBookingAsync(status);
        _factory.Clock.SetUtcNow(At(10, 0));

        HttpResponseMessage response = await CheckInAsync(token, id);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("detail").GetString()!.ShouldContain(expectedText);
        body.GetProperty("currentStatus").GetString().ShouldBe(expectedText);
        (await GetBookingAsync(id)).Status.ShouldBe(status);
    }

    [Fact]
    public async Task 報到與釋放並行_只有一方成功_最終狀態一致()
    {
        // 範例 7.3：報到（時鐘在截止前）與背景釋放（時鐘已到截止點）同時打同一筆。
        // 兩者都是 WHERE status = 'confirmed' 的條件式 UPDATE，由 PG 列鎖序列化；重複多次以提高撞上的機率。
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        for (int i = 1; i <= 30; i++)
        {
            DateTime start = Start.AddDays(i);
            Guid id = await _factory.InsertBookingAsync(roomId, alice.Id, start, start.AddHours(1));
            _factory.Clock.SetUtcNow(start.AddMinutes(15).AddMilliseconds(-100));

            Task<HttpResponseMessage> checkIn = CheckInAsync(token, id);
            Task<int> release = ReleaseAtAsync(id, start.AddMinutes(15));
            await Task.WhenAll(checkIn, release);

            HttpResponseMessage response = await checkIn;
            int released = await release;
            Booking booking = await GetBookingAsync(id);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                released.ShouldBe(0);
                booking.Status.ShouldBe(BookingStatus.CheckedIn);
                booking.ReleasedAt.ShouldBeNull();
            }
            else
            {
                response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
                released.ShouldBe(1);
                booking.Status.ShouldBe(BookingStatus.Released);
                booking.CheckedInAt.ShouldBeNull();
            }
        }
    }

    // 模擬背景排程：以「已到截止點」的時間點執行與 NoShowReleaser 相同的條件式 UPDATE
    private async Task<int> ReleaseAtAsync(Guid bookingId, DateTime releaseNow)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Database.ExecuteSqlAsync($"""
            UPDATE meeting.bookings SET status = 'released', released_at = {releaseNow}
            WHERE id = {bookingId} AND status = 'confirmed'
              AND lower(period) + {BookingRules.CheckInDeadline} <= {releaseNow}
            """);
    }
}
