using System.Net;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.Bookings;

/// <summary>範例 1.2–1.6：Period 時間規則透過 HTTP 的端到端驗證（拒絕 400、邊界成功 201）。</summary>
public sealed class CreateBookingPeriodRulesTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static DateTimeOffset Local(int month, int day, int hour, int minute) =>
        new(2026, month, day, hour, minute, 0, Taipei);

    /// <summary>送出預約並回傳狀態碼與回應本文（用來檢查拒絕原因）。</summary>
    private async Task<(HttpStatusCode Status, string Body)> BookAsync(
        DateTimeOffset start, DateTimeOffset end, DateTime? now = null)
    {
        _factory.Clock.SetUtcNow(now ?? ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(token, roomId, start, end);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task 開始時間未對齊Slot_回傳400()
    {
        // 範例 1.2：10:10–11:00
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 10, 10), Local(11, 3, 11, 0));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("開始和結束時間必須對齊 15 分鐘");
    }

    [Fact]
    public async Task 結束時間未對齊Slot_回傳400()
    {
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 10, 0), Local(11, 3, 11, 5));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("開始和結束時間必須對齊 15 分鐘");
    }

    [Fact]
    public async Task 剛好4小時可以成功()
    {
        // 範例 1.3
        (HttpStatusCode status, _) = await BookAsync(Local(11, 3, 10, 0), Local(11, 3, 14, 0));

        status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 超過4小時_回傳400()
    {
        // 範例 1.3：4 小時 15 分
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 10, 0), Local(11, 3, 14, 15));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("最長 4 小時");
    }

    [Fact]
    public async Task 短於15分鐘_回傳400()
    {
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 10, 0), Local(11, 3, 10, 0));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("最短 15 分鐘");
    }

    [Fact]
    public async Task 開始時間早於現在_回傳400()
    {
        // 範例 1.4：現在 09:07，預約 09:00 開始
        DateTime now = Local(11, 2, 9, 7).UtcDateTime;

        (HttpStatusCode status, string body) = await BookAsync(Local(11, 2, 9, 0), Local(11, 2, 10, 0), now);

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("開始時間必須晚於現在");
    }

    [Fact]
    public async Task 開始時間恰好等於現在_回傳400()
    {
        // 邊界：start 必須嚴格大於現在
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 2, 9, 0), Local(11, 2, 10, 0));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("開始時間必須晚於現在");
    }

    [Fact]
    public async Task 開始時間晚於現在的下一個Slot可以成功()
    {
        // 範例 1.4：現在 09:07，預約 09:15–10:00
        DateTime now = Local(11, 2, 9, 7).UtcDateTime;

        (HttpStatusCode status, _) = await BookAsync(Local(11, 2, 9, 15), Local(11, 2, 10, 0), now);

        status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 開始時間在30天內的最後一個Slot可以成功()
    {
        // 範例 1.5：現在 11-02 09:00，12-02 08:45 開始
        (HttpStatusCode status, _) = await BookAsync(Local(12, 2, 8, 45), Local(12, 2, 9, 0));

        status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 開始時間剛好等於現在加30天_回傳400()
    {
        // 範例 1.5：12-02 09:00
        (HttpStatusCode status, string body) = await BookAsync(Local(12, 2, 9, 0), Local(12, 2, 9, 15));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("只能預約 30 天內");
    }

    [Fact]
    public async Task 剛好在20點結束可以成功()
    {
        // 範例 1.6
        (HttpStatusCode status, _) = await BookAsync(Local(11, 3, 19, 0), Local(11, 3, 20, 0));

        status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 結束時間超過20點_回傳400()
    {
        // 範例 1.6：19:30–20:15
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 19, 30), Local(11, 3, 20, 15));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("超出開放時間 08:00–20:00");
    }

    [Fact]
    public async Task 開始時間早於8點_回傳400()
    {
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 3, 7, 45), Local(11, 3, 8, 30));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("超出開放時間 08:00–20:00");
    }

    [Fact]
    public async Task 週六不開放_回傳400()
    {
        // 範例 1.6：2026-11-07 為週六
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 7, 10, 0), Local(11, 7, 11, 0));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("週末不開放");
    }

    [Fact]
    public async Task 週日不開放_回傳400()
    {
        (HttpStatusCode status, string body) = await BookAsync(Local(11, 8, 10, 0), Local(11, 8, 11, 0));

        status.ShouldBe(HttpStatusCode.BadRequest);
        body.ShouldContain("週末不開放");
    }

    [Fact]
    public async Task 開放時間以AsiaTaipei判斷_與請求帶的時區位移無關()
    {
        // 同一瞬間：UTC 02:00 = 台北 10:00，用 +00:00 表示仍在開放時間內
        var start = new DateTimeOffset(2026, 11, 3, 2, 0, 0, TimeSpan.Zero);

        (HttpStatusCode status, _) = await BookAsync(start, start.AddHours(1));

        status.ShouldBe(HttpStatusCode.Created);
    }
}
