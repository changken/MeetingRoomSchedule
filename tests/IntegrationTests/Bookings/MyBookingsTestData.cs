using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

/// <summary>「我的預約」測試用的資料 helper：直接寫 DB，因為建立 Booking 的端點是另一張 ticket。</summary>
internal static class MyBookingsTestData
{
    public static async Task<Room> CreateRoomAsync(this IntegrationTestWebAppFactory factory, string? name = null, int capacity = 10)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var room = new Room(Guid.NewGuid(), name ?? $"Room-{Guid.NewGuid():N}", capacity, DateTime.UtcNow);
        dbContext.Rooms.Add(room);
        await dbContext.SaveChangesAsync();

        return room;
    }

    /// <summary>建立 Employee 並回傳可用的 JWT。</summary>
    public static async Task<(Employee Employee, string Token)> CreateEmployeeWithTokenAsync(
        this IntegrationTestWebAppFactory factory,
        string displayName,
        EmployeeRole role = EmployeeRole.Employee)
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        Employee employee = await factory.CreateEmployeeAsync(email, displayName, role, sub);

        return (employee, TestJwt.Create(sub, email));
    }

    /// <summary>直接用 raw SQL 寫入任意狀態的 Booking；時間為 UTC。</summary>
    public static async Task<Guid> InsertBookingAsync(
        this IntegrationTestWebAppFactory factory,
        Guid roomId,
        Guid organizerId,
        string subject,
        DateTime start,
        DateTime end,
        string status = "confirmed",
        Guid? cancelledBy = null,
        string? cancelReason = null)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid();
        DateTime? cancelledAt = status == "cancelled" ? start.AddHours(-1) : null;
        DateTime? checkedInAt = status == "checked_in" ? start : null;
        DateTime? releasedAt = status == "released" ? start.AddMinutes(15) : null;

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.bookings
                (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at,
                 checked_in_at, cancelled_at, cancelled_by, cancel_reason, released_at)
            VALUES
                ({id}, {roomId}, {organizerId}, {subject}, 2, tstzrange({start}, {end}, '[)'), {status}, {DateTime.UtcNow},
                 {checkedInAt}, {cancelledAt}, {cancelledBy}, {cancelReason}, {releasedAt})
            """);

        return id;
    }
}
