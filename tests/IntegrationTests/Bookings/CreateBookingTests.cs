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

public sealed class CreateBookingTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 正常建立Booking_回傳201與Confirmed的資料()
    {
        // 範例 1.1：現在 2026-11-02 09:00，Alice 預約 B（容量 8）11-03 10:00–11:00，主題「週會」6 人
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 8);
        (Employee alice, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            token, roomId, ExampleStart, ExampleEnd, "週會", 6);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Guid id = body.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().ShouldEndWith($"/bookings/{id}");
        body.GetProperty("room").GetProperty("id").GetGuid().ShouldBe(roomId);
        body.GetProperty("room").GetProperty("name").GetString().ShouldStartWith("Room-");
        body.GetProperty("organizer").GetProperty("id").GetGuid().ShouldBe(alice.Id);
        body.GetProperty("organizer").GetProperty("displayName").GetString().ShouldBe("Alice");
        body.GetProperty("subject").GetString().ShouldBe("週會");
        body.GetProperty("expectedAttendees").GetInt32().ShouldBe(6);
        body.GetProperty("start").GetDateTimeOffset().ShouldBe(ExampleStart);
        body.GetProperty("end").GetDateTimeOffset().ShouldBe(ExampleEnd);
        body.GetProperty("status").GetString().ShouldBe("Confirmed");

        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Booking saved = await dbContext.Set<Booking>().SingleAsync(b => b.Id == id);
        saved.Status.ShouldBe(BookingStatus.Confirmed);
        saved.OrganizerId.ShouldBe(alice.Id);
    }

    [Fact]
    public async Task Subject空白_回傳400()
    {
        // 範例 1.7
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            token, roomId, ExampleStart, ExampleEnd, "   ");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 預計人數超過Capacity_回傳422並說明人數與容量()
    {
        // 範例 1.7：A 容量 4，預計 6 人
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(capacity: 4);
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            token, roomId, ExampleStart, ExampleEnd, expectedAttendees: 6);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("detail").GetString().ShouldBe("預計人數 6 超過容量 4");
    }

    [Fact]
    public async Task 預約已停用的Room_回傳422()
    {
        // 範例 1.8
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync(isActive: false);
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(token, roomId, ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("detail").GetString().ShouldBe("會議室已停用");
    }

    [Fact]
    public async Task 預約不存在的Room_回傳404()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        HttpResponseMessage response = await HttpClient.PostBookingAsync(token, Guid.NewGuid(), ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 未帶Token_回傳401()
    {
        HttpResponseMessage response = await HttpClient.PostBookingAsync(null, Guid.NewGuid(), ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task 非Employee帳號_回傳403()
    {
        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            CreateUnknownAccountToken(), Guid.NewGuid(), ExampleStart, ExampleEnd);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
