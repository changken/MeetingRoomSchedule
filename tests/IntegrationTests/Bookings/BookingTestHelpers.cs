using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

/// <summary>
/// Booking 整合測試共用的 helper（建立 Room／Employee、發 JWT、送出建立 Booking 的請求）。
/// 全是擴充方法，後續測試直接 using static 或同命名空間即可重用。
/// </summary>
internal static class BookingTestHelpers
{
    /// <summary>範例的「現在」：2026-11-02（一）09:00 Asia/Taipei。</summary>
    internal static readonly DateTime ExampleNow = new(2026, 11, 2, 1, 0, 0, DateTimeKind.Utc);

    /// <summary>範例 1.1 的 Period：2026-11-03（二）10:00–11:00 Asia/Taipei。</summary>
    internal static readonly DateTimeOffset ExampleStart = new(2026, 11, 3, 10, 0, 0, TimeSpan.FromHours(8));

    internal static readonly DateTimeOffset ExampleEnd = ExampleStart.AddHours(1);

    /// <summary>直接寫 DB 建立 Room（名稱唯一，可指定名稱）；isActive 為 false 時模擬 Deactivated Room。</summary>
    internal static async Task<Room> CreateRoomAsync(
        this IntegrationTestWebAppFactory factory, string? name = null, int capacity = 10, bool isActive = true)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var room = new Room(Guid.NewGuid(), name ?? $"Room-{Guid.NewGuid():N}", capacity, DateTime.UtcNow);
        dbContext.Rooms.Add(room);
        await dbContext.SaveChangesAsync();

        if (!isActive)
        {
            await dbContext.Database.ExecuteSqlAsync($"UPDATE meeting.rooms SET is_active = false WHERE id = {room.Id}");
        }

        return room;
    }

    internal static async Task<Guid> CreateBookableRoomAsync(
        this IntegrationTestWebAppFactory factory, int capacity = 10, bool isActive = true) =>
        (await factory.CreateRoomAsync(capacity: capacity, isActive: isActive)).Id;

    /// <summary>各建一個 Room 與 Employee（Organizer），回傳兩者的 Id。</summary>
    internal static async Task<(Guid RoomId, Guid OrganizerId)> CreateRoomAndEmployeeAsync(
        this IntegrationTestWebAppFactory factory, string displayName = "Alice")
    {
        Room room = await factory.CreateRoomAsync();
        Employee employee = await factory.CreateEmployeeAsync($"{Guid.NewGuid():N}@example.com", displayName);
        return (room.Id, employee.Id);
    }

    /// <summary>建立 Employee 並簽一張對應的 JWT；回傳 Employee 與 token，可同時準備多位員工。</summary>
    internal static async Task<(Employee Employee, string Token)> CreateEmployeeAndTokenAsync(
        this IntegrationTestWebAppFactory factory, string displayName, EmployeeRole role = EmployeeRole.Employee)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        Employee employee = await factory.CreateEmployeeAsync(email, displayName, role, sub);
        return (employee, TestJwt.Create(sub, email));
    }

    /// <summary>簽一張驗證會通過、但 employees 裡找不到對應 Account 的 JWT。</summary>
    internal static string CreateUnknownAccountToken() =>
        TestJwt.Create(Guid.NewGuid(), $"{Guid.NewGuid():N}@example.com");

    /// <summary>
    /// 送出 POST /bookings。每次請求自帶 token（不動 HttpClient 的預設標頭，方便多人／並行）；
    /// 預設每次送新的 Idempotency-Key，要測重試時傳入同一個 key。
    /// </summary>
    internal static async Task<HttpResponseMessage> PostBookingAsync(
        this HttpClient httpClient,
        string? token,
        Guid roomId,
        DateTimeOffset start,
        DateTimeOffset end,
        string subject = "週會",
        int expectedAttendees = 2,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/bookings")
        {
            Content = JsonContent.Create(new { roomId, start, end, subject, expectedAttendees })
        };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.Add("Idempotency-Key", idempotencyKey ?? Guid.NewGuid().ToString());

        return await httpClient.SendAsync(request);
    }

    /// <summary>
    /// 用 raw SQL 直接寫入任意狀態的 Booking（繞過 handler，才能準備各種狀態、故意違反約束）；時間為 UTC。
    /// fillTimestamps 為 true 時，依狀態補上一致的時間戳（checked_in_at／cancelled_at＋cancelled_by／released_at）；
    /// 要測「狀態與時間戳不一致」時傳 false。rawStatus 可寫入非法的狀態文字。
    /// </summary>
    internal static async Task<Guid> InsertBookingAsync(
        this IntegrationTestWebAppFactory factory,
        Guid roomId,
        Guid organizerId,
        DateTime start,
        DateTime end,
        BookingStatus status = BookingStatus.Confirmed,
        string subject = "週會",
        Guid? cancelledBy = null,
        string? cancelReason = null,
        DateTime? cancelledAt = null,
        string bounds = "[)",
        bool fillTimestamps = true,
        string? rawStatus = null)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid();
        string statusText = rawStatus ?? status.ToText();
        DateTime? checkedInAt = fillTimestamps && status == BookingStatus.CheckedIn ? start : null;
        DateTime? releasedAt = fillTimestamps && status == BookingStatus.Released ? start.AddMinutes(15) : null;
        if (fillTimestamps && status == BookingStatus.Cancelled)
        {
            cancelledAt ??= start.AddHours(-1);
            cancelledBy ??= organizerId;
        }

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.bookings
                (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at,
                 checked_in_at, cancelled_at, cancelled_by, cancel_reason, released_at)
            VALUES
                ({id}, {roomId}, {organizerId}, {subject}, 2, tstzrange({start}, {end}, {bounds}), {statusText}, {DateTime.UtcNow},
                 {checkedInAt}, {cancelledAt}, {cancelledBy}, {cancelReason}, {releasedAt})
            """);

        return id;
    }
}
