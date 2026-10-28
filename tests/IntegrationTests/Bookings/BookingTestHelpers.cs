using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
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

    /// <summary>直接寫 DB 建立 Room（名稱唯一）；isActive 為 false 時模擬 Deactivated Room。</summary>
    internal static async Task<Guid> CreateBookableRoomAsync(
        this IntegrationTestWebAppFactory factory, int capacity = 10, bool isActive = true)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var room = new Room(Guid.NewGuid(), $"Room-{Guid.NewGuid():N}", capacity, DateTime.UtcNow);
        dbContext.Rooms.Add(room);
        await dbContext.SaveChangesAsync();

        if (!isActive)
        {
            await dbContext.Database.ExecuteSqlAsync($"UPDATE meeting.rooms SET is_active = false WHERE id = {room.Id}");
        }

        return room.Id;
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
}
