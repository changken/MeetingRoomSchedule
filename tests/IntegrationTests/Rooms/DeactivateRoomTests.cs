using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.Rooms;

/// <summary>範例 9.1、9.2、9.3、10.3：安全停用 Room（POST /rooms/{id}/deactivate）。</summary>
public sealed class DeactivateRoomTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task<HttpResponseMessage> DeactivateAsync(string token, Guid roomId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/rooms/{roomId}/deactivate");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await HttpClient.SendAsync(request);
    }

    private async Task<bool> IsActiveAsync(Guid roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Room>().Where(r => r.Id == roomId).Select(r => r.IsActive).SingleAsync();
    }

    [Fact]
    public async Task 還有未來或進行中的ActiveBooking_停用被拒_回409並列出這兩筆()
    {
        // 範例 9.1：現在 11-03 09:00；Bob 10:00–11:00（Confirmed），Carol 08:30–09:30（Checked-in，進行中）
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (Employee carol, _) = await _factory.CreateEmployeeAndTokenAsync("Carol");
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.FromHours(8)).UtcDateTime);
        await _factory.InsertBookingAsync(roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, subject: "面試");
        DateTime carolStart = new DateTimeOffset(2026, 11, 3, 8, 30, 0, TimeSpan.FromHours(8)).UtcDateTime;
        await _factory.InsertBookingAsync(roomId, carol.Id, carolStart, carolStart.AddHours(1), BookingStatus.CheckedIn, "站會");

        HttpResponseMessage response = await DeactivateAsync(daveToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using var body =JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonElement blocking = body.RootElement.GetProperty("blockingBookings");
        blocking.GetArrayLength().ShouldBe(2);
        blocking[0].GetProperty("subject").GetString().ShouldBe("站會");
        blocking[0].GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Carol");
        blocking[0].GetProperty("start").GetDateTimeOffset().ShouldBe(carolStart);
        blocking[1].GetProperty("subject").GetString().ShouldBe("面試");
        blocking[1].GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Bob");
        (await IsActiveAsync(roomId)).ShouldBeTrue();
    }

    [Fact]
    public async Task 只剩過去_已取消_已釋放的Booking_可以停用()
    {
        // 範例 9.2
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        _factory.Clock.SetUtcNow(ExampleNow);
        DateTime past = ExampleStart.UtcDateTime.AddDays(-2);
        await _factory.InsertBookingAsync(roomId, bob.Id, past, past.AddHours(1));
        await _factory.InsertBookingAsync(roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, BookingStatus.Cancelled, cancelReason: "取消");
        await _factory.InsertBookingAsync(roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, BookingStatus.Released);

        HttpResponseMessage response = await DeactivateAsync(daveToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsActiveAsync(roomId)).ShouldBeFalse();
    }

    [Fact]
    public async Task 已過報到截止點但還沒被排程釋放的Booking_不阻擋停用()
    {
        // ADR 0003：停用前先釋放該 Room 逾時的 Booking；開始後 20 分鐘仍未報到，視同已釋放
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        _factory.Clock.SetUtcNow(ExampleStart.UtcDateTime.AddMinutes(20));
        await _factory.InsertBookingAsync(roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime);

        HttpResponseMessage response = await DeactivateAsync(daveToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsActiveAsync(roomId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Booking剛好在現在結束_不阻擋停用()
    {
        // 邊界：結束時間「晚於」現在才阻擋；Period 是 [start, end)
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);
        _factory.Clock.SetUtcNow(ExampleEnd.UtcDateTime);
        await _factory.InsertBookingAsync(roomId, bob.Id, ExampleStart.UtcDateTime, ExampleEnd.UtcDateTime, BookingStatus.CheckedIn);

        HttpResponseMessage response = await DeactivateAsync(daveToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task 一般Employee停用Room_回403且Room維持啟用()
    {
        // 範例 10.3
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await DeactivateAsync(aliceToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await IsActiveAsync(roomId)).ShouldBeTrue();
    }

    [Fact]
    public async Task 重複停用已停用的Room_不出錯且維持停用()
    {
        Guid roomId = await _factory.CreateBookableRoomAsync(isActive: false);
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);

        HttpResponseMessage response = await DeactivateAsync(daveToken, roomId);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await IsActiveAsync(roomId)).ShouldBeFalse();
    }

    [Fact]
    public async Task 停用不存在的Room_回404()
    {
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);

        HttpResponseMessage response = await DeactivateAsync(daveToken, Guid.NewGuid());

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 停用和建立Booking並行_結果只會是其中一種_且不會留下停用Room上的未來ActiveBooking()
    {
        // 範例 9.3：重複多次，每次一間新的 Room
        _factory.Clock.SetUtcNow(ExampleNow);
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (_, string daveToken) = await _factory.CreateEmployeeAndTokenAsync("Dave", EmployeeRole.Admin);

        for (int i = 0; i < 20; i++)
        {
            Guid roomId = await _factory.CreateBookableRoomAsync();

            Task<HttpResponseMessage> deactivate = Task.Run(() => DeactivateAsync(daveToken, roomId));
            Task<HttpResponseMessage> book = Task.Run(() => HttpClient.PostBookingAsync(aliceToken, roomId, ExampleStart, ExampleEnd));
            HttpResponseMessage deactivateResponse = await deactivate;
            HttpResponseMessage bookResponse = await book;

            bool deactivateFirst = deactivateResponse.StatusCode == HttpStatusCode.NoContent
                && bookResponse.StatusCode == HttpStatusCode.UnprocessableEntity;
            bool bookFirst = bookResponse.StatusCode == HttpStatusCode.Created
                && deactivateResponse.StatusCode == HttpStatusCode.Conflict;
            (deactivateFirst || bookFirst).ShouldBeTrue(
                $"第 {i} 次：停用 {deactivateResponse.StatusCode}、預約 {bookResponse.StatusCode}");

            if (bookFirst)
            {
                (await IsActiveAsync(roomId)).ShouldBeTrue();
                (await deactivateResponse.Content.ReadAsStringAsync()).ShouldContain("blockingBookings");
            }
            else
            {
                (await IsActiveAsync(roomId)).ShouldBeFalse();
                (await bookResponse.Content.ReadAsStringAsync()).ShouldContain("會議室已停用");
            }
        }
    }
}
