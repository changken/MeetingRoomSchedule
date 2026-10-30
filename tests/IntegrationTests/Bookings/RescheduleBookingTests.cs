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

/// <summary>範例 6.1–6.7、8.2：改期 Booking 主流程（#31）與重疊衝突、並行取消互斥（#32）。</summary>
public sealed class RescheduleBookingTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static DateTimeOffset Local(int hour, int minute) => new(2026, 11, 3, hour, minute, 0, Taipei);

    private async Task<HttpResponseMessage> PostRescheduleAsync(
        string? token, Guid bookingId, Guid roomId, DateTimeOffset start, DateTimeOffset end, int? expectedAttendees = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/bookings/{bookingId}/reschedule")
        {
            Content = JsonContent.Create(new { roomId, start, end, expectedAttendees })
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await HttpClient.SendAsync(request);
    }

    private async Task<Booking> GetBookingAsync(Guid bookingId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().AsNoTracking().SingleAsync(b => b.Id == bookingId);
    }

    private async Task ExecuteAsync(FormattableString sql)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.ExecuteSqlAsync(sql);
    }

    [Fact]
    public async Task 正常改期_Booking的Id不變_原時段立即讓出()
    {
        // 範例 6.1：Alice 在 B 預約 10:00–11:00，改到 C 14:00–15:00
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync();
        Guid roomC = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Guid bookingId = await _factory.InsertBookingAsync(roomB, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomC, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().ShouldBe(bookingId);
        body.GetProperty("room").GetProperty("id").GetGuid().ShouldBe(roomC);
        body.GetProperty("start").GetDateTimeOffset().ShouldBe(Local(14, 0));
        body.GetProperty("end").GetDateTimeOffset().ShouldBe(Local(15, 0));
        body.GetProperty("status").GetString().ShouldBe("confirmed");
        Booking stored = await GetBookingAsync(bookingId);
        stored.RoomId.ShouldBe(roomC);
        stored.Period.LowerBound.ShouldBe(Local(14, 0).UtcDateTime);

        // 原時段立即讓出：Bob 可以預約 B 10:00–11:00
        (await HttpClient.PostBookingAsync(bobToken, roomB, ExampleStart, ExampleEnd))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task 改期到與自己原本重疊的時段_成功_不與自己衝突()
    {
        // 範例 6.3：原本 10:00–11:00，改成 10:30–11:30
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(
            aliceToken, bookingId, roomId, Local(10, 30), Local(11, 30));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetBookingAsync(bookingId)).Period.LowerBound.ShouldBe(Local(10, 30).UtcDateTime);
    }

    [Fact]
    public async Task 沒指定人數時沿用原本的人數_指定時更新()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 10);
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        (await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0)))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetBookingAsync(bookingId)).ExpectedAttendees.ShouldBe(2);

        (await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0), expectedAttendees: 6))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetBookingAsync(bookingId)).ExpectedAttendees.ShouldBe(6);
    }

    [Fact]
    public async Task 已經開始的預約不能改期_回傳409()
    {
        // 範例 6.4：10:00 開始，現在 10:05，仍在寬限時間內
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        _factory.Clock.SetUtcNow(Local(10, 5).UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("已經開始的預約不能改期");
        (await GetBookingAsync(bookingId)).Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
    }

    [Fact]
    public async Task 已過報到截止但排程還沒釋放的預約改期_先釋放再回409預約已被釋放()
    {
        // 10:00 開始、截止點 10:15；現在剛好 10:15，排程還沒跑
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        _factory.Clock.SetUtcNow(Local(10, 15).UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("detail").GetString()!.ShouldContain("預約已被釋放");
        body.GetProperty("currentStatus").GetString().ShouldBe("released");
        Booking stored = await GetBookingAsync(bookingId);
        stored.Status.ShouldBe(BookingStatus.Released);
        stored.Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
    }

    [Fact]
    public async Task 已報到的預約即使尚未開始也不能改期_回傳409()
    {
        // 範例 6.5
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(
            roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, BookingStatus.CheckedIn);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("已報到的預約不能改期");
    }

    [Theory]
    [InlineData(BookingStatus.Cancelled, "cancelled")]
    [InlineData(BookingStatus.Released, "released")]
    public async Task 已取消或已釋放的預約不能改期_回傳409並附上目前狀態(BookingStatus status, string expectedText)
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(
            roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, status);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("currentStatus").GetString().ShouldBe(expectedText);
    }

    [Fact]
    public async Task 新人數超過目標Room容量_回傳422()
    {
        // 範例 6.6（調整人數）
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(
            aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0), expectedAttendees: 9);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await GetBookingAsync(bookingId)).Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
    }

    [Fact]
    public async Task 只改時間但Room容量已調降到不足_回傳422()
    {
        // 範例 6.6（Room 容量調降）：原人數 2，Room 容量調成 1
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        await ExecuteAsync($"UPDATE meeting.rooms SET capacity = 1 WHERE id = {roomId}");

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Admin無法改期他人的預約_回傳403()
    {
        // 範例 6.7
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, _) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string adminToken) = await _factory.CreateEmployeeAndTokenAsync("Admin", EmployeeRole.Admin);
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(adminToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GetBookingAsync(bookingId)).Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
    }

    [Fact]
    public async Task 一般員工無法改期他人的預約_回傳403()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, _) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(bobToken, bookingId, roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(14, 10, 15, 0)] // 不是 15 分鐘 slot
    [InlineData(14, 0, 14, 0)] // 長度不足
    [InlineData(9, 0, 14, 0)] // 超過 4 小時
    [InlineData(6, 0, 7, 0)] // 營業時間外
    public async Task 新Period違反Period規則_回傳400(int sh, int sm, int eh, int em)
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, Local(sh, sm), Local(eh, em));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 新Period落在週末_回傳400()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        var saturday = new DateTimeOffset(2026, 11, 7, 10, 0, 0, Taipei);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, roomId, saturday, saturday.AddHours(1));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 改期到已停用的Room_回傳422()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        Guid disabledRoomId = await _factory.CreateBookableRoomAsync(isActive: false);
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, disabledRoomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await GetBookingAsync(bookingId)).RoomId.ShouldBe(roomId);
    }

    [Fact]
    public async Task 目標Room不存在_回傳404()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomId, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, bookingId, Guid.NewGuid(), Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Booking不存在_回傳404()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, Guid.NewGuid(), roomId, Local(14, 0), Local(15, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 目標時段有逾時未報到的預約_寫入前先釋放_改期成功()
    {
        // 範例 8.2 的改期版：Bob 在 C 10:00–11:00 未報到，現在 10:15:20 尚未被排程釋放；
        // Alice 把同日 16:00 的 Booking 改到 C 10:30–11:00
        Guid roomC = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Guid bobBookingId = await _factory.InsertBookingAsync(roomC, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        Guid aliceBookingId = await _factory.InsertBookingAsync(
            roomC, alice.Id, Local(16, 0).UtcDateTime, Local(17, 0).UtcDateTime);
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 10, 15, 20, Taipei).UtcDateTime);

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, aliceBookingId, roomC, Local(10, 30), Local(11, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetBookingAsync(bobBookingId)).Status.ShouldBe(BookingStatus.Released);
        (await GetBookingAsync(aliceBookingId)).Period.LowerBound.ShouldBe(Local(10, 30).UtcDateTime);
    }

    [Fact]
    public async Task 改期撞到別人的預約_回傳409並附上衝突的Booking_原預約不變()
    {
        // 範例 6.2：Alice 預約 B 10:00–11:00；Bob 預約 C 14:00–15:00「面試」；Alice 改期成 C 14:30–15:30
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync();
        Guid roomC = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        Guid aliceBookingId = await _factory.InsertBookingAsync(roomB, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);
        Guid bobBookingId = await _factory.InsertBookingAsync(
            roomC, bob.Id, Local(14, 0).UtcDateTime, Local(15, 0).UtcDateTime, subject: "面試");

        HttpResponseMessage response = await PostRescheduleAsync(aliceToken, aliceBookingId, roomC, Local(14, 30), Local(15, 30));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement conflict = body.GetProperty("conflictingBooking");
        conflict.GetProperty("id").GetGuid().ShouldBe(bobBookingId);
        conflict.GetProperty("start").GetDateTimeOffset().ShouldBe(Local(14, 0));
        conflict.GetProperty("end").GetDateTimeOffset().ShouldBe(Local(15, 0));
        conflict.GetProperty("subject").GetString().ShouldBe("面試");
        conflict.GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Bob");

        // 交易回滾：Alice 原本的 B 10:00–11:00 仍然有效
        Booking stored = await GetBookingAsync(aliceBookingId);
        stored.RoomId.ShouldBe(roomB);
        stored.Status.ShouldBe(BookingStatus.Confirmed);
        stored.Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
        stored.Period.UpperBound.ShouldBe(ExampleEnd.UtcDateTime);
    }

    [Fact]
    public async Task 同一筆預約同時取消與改期_互斥且不留下中間狀態()
    {
        // User Story 22：Alice 同時送出取消與改期；列鎖讓兩者排隊，結果必須是可解釋的其中一種
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync();
        Guid roomC = await _factory.CreateBookableRoomAsync();
        (Employee alice, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bookingId = await _factory.InsertBookingAsync(roomB, alice.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        async Task<HttpResponseMessage> SendCancelAsync()
        {
            using var cancelRequest = new HttpRequestMessage(HttpMethod.Post, $"/bookings/{bookingId}/cancel")
            {
                Content = JsonContent.Create(new { reason = (string?)null })
            };
            cancelRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", aliceToken);
            return await HttpClient.SendAsync(cancelRequest);
        }

        Task<HttpResponseMessage> cancelTask = SendCancelAsync();
        Task<HttpResponseMessage> rescheduleTask = PostRescheduleAsync(aliceToken, bookingId, roomC, Local(14, 0), Local(15, 0));
        HttpResponseMessage[] responses = await Task.WhenAll(cancelTask, rescheduleTask);
        HttpResponseMessage cancel = responses[0];
        HttpResponseMessage reschedule = responses[1];

        // 不可有 5xx；取消一定成功（改期不會讓預約變成不可取消）
        cancel.StatusCode.ShouldBe(HttpStatusCode.OK);
        Booking stored = await GetBookingAsync(bookingId);
        stored.Status.ShouldBe(BookingStatus.Cancelled);
        if (reschedule.StatusCode == HttpStatusCode.Conflict)
        {
            // 取消先贏：改期收到 409，Booking 維持原時段與原 Room
            stored.RoomId.ShouldBe(roomB);
            stored.Period.LowerBound.ShouldBe(ExampleStart.UtcDateTime);
        }
        else
        {
            // 改期先贏、取消排在後面：Booking 是整筆新時段加已取消，不會是混合狀態
            reschedule.StatusCode.ShouldBe(HttpStatusCode.OK);
            stored.RoomId.ShouldBe(roomC);
            stored.Period.LowerBound.ShouldBe(Local(14, 0).UtcDateTime);
        }
    }
}
