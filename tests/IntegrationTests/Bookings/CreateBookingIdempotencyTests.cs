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

/// <summary>範例 2.6 與 ADR 0005：建立 Booking 的冪等（Idempotency-Key）。</summary>
public sealed class CreateBookingIdempotencyTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private async Task<int> CountBookingsAsync(Guid roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().CountAsync(b => b.RoomId == roomId);
    }

    [Fact]
    public async Task 未帶IdempotencyKey_回傳400()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/bookings")
        {
            Content = JsonContent.Create(new
            {
                roomId,
                start = ExampleStart,
                end = ExampleEnd,
                subject = "週會",
                expectedAttendees = 2
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response = await HttpClient.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CountBookingsAsync(roomId)).ShouldBe(0);
    }

    [Fact]
    public async Task 同Organizer同key同內容重試_回傳原本那筆與相同狀態碼且不多筆()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        string key = Guid.NewGuid().ToString();

        HttpResponseMessage first = await HttpClient.PostBookingAsync(
            token, roomId, ExampleStart, ExampleEnd, idempotencyKey: key);
        HttpResponseMessage retry = await HttpClient.PostBookingAsync(
            token, roomId, ExampleStart, ExampleEnd, idempotencyKey: key);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonElement firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement retryBody = await retry.Content.ReadFromJsonAsync<JsonElement>();
        retryBody.GetProperty("id").GetGuid().ShouldBe(firstBody.GetProperty("id").GetGuid());
        retryBody.GetProperty("subject").GetString().ShouldBe("週會");
        retryBody.GetProperty("status").GetString().ShouldBe("confirmed");
        retry.Headers.Location.ShouldBe(first.Headers.Location);
        (await CountBookingsAsync(roomId)).ShouldBe(1);
    }

    [Fact]
    public async Task 同Organizer同key但內容不同_回傳422()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync(capacity: 8);
        Guid roomC = await _factory.CreateBookableRoomAsync(capacity: 20);
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        string key = Guid.NewGuid().ToString();

        (await HttpClient.PostBookingAsync(token, roomB, ExampleStart, ExampleEnd, idempotencyKey: key))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            token, roomC, ExampleStart, ExampleEnd, idempotencyKey: key);

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        string body = await response.Content.ReadAsStringAsync();
        body.ShouldContain("Idempotency-Key 已用於不同的請求");
        (await CountBookingsAsync(roomC)).ShouldBe(0);
    }

    [Fact]
    public async Task 不同Organizer使用相同key_彼此獨立()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomB = await _factory.CreateBookableRoomAsync(capacity: 8);
        Guid roomC = await _factory.CreateBookableRoomAsync(capacity: 20);
        (_, string aliceToken) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        (Employee bob, string bobToken) = await _factory.CreateEmployeeAndTokenAsync("Bob");
        string key = Guid.NewGuid().ToString();

        (await HttpClient.PostBookingAsync(aliceToken, roomB, ExampleStart, ExampleEnd, idempotencyKey: key))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        HttpResponseMessage response = await HttpClient.PostBookingAsync(
            bobToken, roomC, ExampleStart, ExampleEnd, idempotencyKey: key);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("organizer").GetProperty("id").GetGuid().ShouldBe(bob.Id);
    }

    [Fact]
    public async Task 同key並行送出_只建立一筆且都回傳同一筆()
    {
        _factory.Clock.SetUtcNow(ExampleNow);
        Guid roomId = await _factory.CreateBookableRoomAsync();
        (_, string token) = await _factory.CreateEmployeeAndTokenAsync("Alice");
        string key = Guid.NewGuid().ToString();

        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            HttpClient.PostBookingAsync(token, roomId, ExampleStart, ExampleEnd, idempotencyKey: key)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        var ids = new HashSet<Guid>();
        foreach (HttpResponseMessage r in responses)
        {
            JsonElement body = await r.Content.ReadFromJsonAsync<JsonElement>();
            ids.Add(body.GetProperty("id").GetGuid());
        }

        ids.Count.ShouldBe(1);
        (await CountBookingsAsync(roomId)).ShouldBe(1);
    }
}
