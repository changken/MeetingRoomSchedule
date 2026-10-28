using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.Bookings;

/// <summary>範例 8.2、8.3：建立 Booking 時，寫入前先在同一個交易內釋放該 Room 已逾時沒報到的 Booking（ADR 0003）。</summary>
public sealed class CreateBookingReleaseTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    // Bob 的 Booking：11-03 10:00–11:00 Asia/Taipei
    private static readonly DateTime BobStart = new DateTimeOffset(2026, 11, 3, 10, 0, 0, Taipei).UtcDateTime;

    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static DateTimeOffset Local(int hour, int minute) => new(2026, 11, 3, hour, minute, 0, Taipei);

    private async Task<BookingStatus> GetStatusAsync(Guid bookingId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().Where(b => b.Id == bookingId).Select(b => b.Status).SingleAsync();
    }

    [Fact]
    public async Task 同Room有過期未報到的預約_寫入前先釋放_新預約成功()
    {
        // 範例 8.2：Bob 預約 B 10:00–11:00 未報到，現在 10:15:20，排程尚未跑；Carol 預約 10:30–11:00
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string carolToken) = await _factory.CreateEmployeeAndTokenAsync("Carol");
        Guid bobBookingId = await _factory.InsertBookingAsync(roomId, bob.Id, BobStart, BobStart.AddHours(1), subject: "面試");
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 10, 15, 20, Taipei).UtcDateTime);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(carolToken, roomId, Local(10, 30), Local(11, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetStatusAsync(bobBookingId)).ShouldBe(BookingStatus.Released);
    }

    [Fact]
    public async Task 尚未過截止點的預約不會被釋放_新預約不會成功()
    {
        // 反例：現在 10:14:59，Bob 的 Booking 仍有效，不能被搶走
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string carolToken) = await _factory.CreateEmployeeAndTokenAsync("Carol");
        Guid bobBookingId = await _factory.InsertBookingAsync(roomId, bob.Id, BobStart, BobStart.AddHours(1), subject: "面試");
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 10, 14, 59, Taipei).UtcDateTime);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(carolToken, roomId, Local(10, 30), Local(11, 0));

        response.StatusCode.ShouldNotBe(HttpStatusCode.Created);
        (await GetStatusAsync(bobBookingId)).ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task 只釋放同一間Room的逾時預約_不影響其他Room()
    {
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        Guid otherRoomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string carolToken) = await _factory.CreateEmployeeAndTokenAsync("Carol");
        Guid otherBookingId = await _factory.InsertBookingAsync(otherRoomId, bob.Id, BobStart, BobStart.AddHours(1), subject: "面試");
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 10, 15, 20, Taipei).UtcDateTime);

        HttpResponseMessage response = await HttpClient.PostBookingAsync(carolToken, roomId, Local(10, 30), Local(11, 0));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetStatusAsync(otherBookingId)).ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task 遲到被釋放後_預約已過去的Slot被拒_預約下一個Slot成功()
    {
        // 範例 8.3 後半：現在 10:20，Alice 預約 10:15–11:00 被拒；10:30–11:00 成功
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee bob, _) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        Guid bobBookingId = await _factory.InsertBookingAsync(roomId, bob.Id, BobStart, BobStart.AddHours(1), subject: "面試");
        _factory.Clock.SetUtcNow(new DateTimeOffset(2026, 11, 3, 10, 20, 0, Taipei).UtcDateTime);

        HttpResponseMessage rejected = await HttpClient.PostBookingAsync(aliceToken, roomId, Local(10, 15), Local(11, 0));
        HttpResponseMessage accepted = await HttpClient.PostBookingAsync(aliceToken, roomId, Local(10, 30), Local(11, 0));

        rejected.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await rejected.Content.ReadAsStringAsync()).ShouldContain("開始時間必須晚於現在");
        accepted.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetStatusAsync(bobBookingId)).ShouldBe(BookingStatus.Released);
    }
}
