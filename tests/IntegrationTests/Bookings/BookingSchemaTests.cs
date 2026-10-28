using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

/// <summary>
/// 直接對 DB 寫入，驗證 migration 的 raw SQL 約束確實存在（ADR 0002：model snapshot 看不到它們）。
/// </summary>
public sealed class BookingSchemaTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Ten = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Eleven = Ten.AddHours(1);
    private static readonly DateTime Twelve = Ten.AddHours(2);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 同一間Room的ActiveBooking時段重疊_資料庫拋出23P01()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        await InsertBookingAsync(roomId, organizerId, Ten, Eleven);

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten.AddMinutes(30), Twelve));

        ex.SqlState.ShouldBe(PostgresErrorCodes.ExclusionViolation);
    }

    [Fact]
    public async Task 時段相接不算重疊()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        await InsertBookingAsync(roomId, organizerId, Ten, Eleven);

        await Should.NotThrowAsync(() => InsertBookingAsync(roomId, organizerId, Eleven, Twelve));
    }

    [Fact]
    public async Task 不同Room的時段重疊不衝突()
    {
        (Guid roomA, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        (Guid roomB, _) = await CreateRoomAndEmployeeAsync();
        await InsertBookingAsync(roomA, organizerId, Ten, Eleven);

        await Should.NotThrowAsync(() => InsertBookingAsync(roomB, organizerId, Ten, Eleven));
    }

    [Fact]
    public async Task 已取消的Booking不佔位()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        await InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: "cancelled", cancelledAt: Ten, cancelledBy: organizerId);

        await Should.NotThrowAsync(() => InsertBookingAsync(roomId, organizerId, Ten, Eleven));
    }

    [Fact]
    public async Task Period不是半開區間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Eleven, bounds: "(]"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Period是空區間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Ten));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是cancelled卻沒有取消時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: "cancelled"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是released卻沒有釋放時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: "released"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是checked_in卻沒有報到時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: "checked_in"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態不是四種之一_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: "completed"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 同一個Organizer重複寫入同一個IdempotencyKey_違反唯一鍵()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        Guid bookingA = await InsertBookingAsync(roomId, organizerId, Ten, Eleven);
        Guid bookingB = await InsertBookingAsync(roomId, organizerId, Eleven, Twelve);
        await InsertIdempotencyKeyAsync(organizerId, "key-1", bookingA);

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertIdempotencyKeyAsync(organizerId, "key-1", bookingB));

        ex.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task 不同Organizer可以使用同一個IdempotencyKey()
    {
        (Guid roomId, Guid organizerA) = await CreateRoomAndEmployeeAsync();
        (_, Guid organizerB) = await CreateRoomAndEmployeeAsync();
        Guid bookingA = await InsertBookingAsync(roomId, organizerA, Ten, Eleven);
        Guid bookingB = await InsertBookingAsync(roomId, organizerB, Eleven, Twelve);
        await InsertIdempotencyKeyAsync(organizerA, "key-1", bookingA);

        await Should.NotThrowAsync(() => InsertIdempotencyKeyAsync(organizerB, "key-1", bookingB));
    }

    [Fact]
    public async Task 約束與索引確實存在()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        List<string> indexes = await dbContext.Database
            .SqlQuery<string>($"SELECT indexname AS \"Value\" FROM pg_indexes WHERE schemaname = 'meeting' AND tablename = 'bookings'")
            .ToListAsync();

        indexes.ShouldContain("ix_bookings_period_confirmed");
        indexes.ShouldContain("ix_bookings_organizer_id_period_start");
    }

    private async Task<(Guid RoomId, Guid OrganizerId)> CreateRoomAndEmployeeAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var room = new Room(Guid.NewGuid(), $"Room-{Guid.NewGuid():N}", 10, DateTime.UtcNow);
        dbContext.Rooms.Add(room);
        var employee = new Employee(
            Guid.NewGuid(), $"{Guid.NewGuid():N}@example.com", "Alice", EmployeeRole.Employee, null, DateTime.UtcNow);
        dbContext.Employees.Add(employee);
        await dbContext.SaveChangesAsync();

        return (room.Id, employee.Id);
    }

    /// <summary>用 raw SQL 直接寫入，繞過 handler，才能故意寫出違反約束的資料。</summary>
    private async Task<Guid> InsertBookingAsync(
        Guid roomId,
        Guid organizerId,
        DateTime start,
        DateTime end,
        string status = "confirmed",
        string bounds = "[)",
        DateTime? cancelledAt = null,
        Guid? cancelledBy = null)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid();

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.bookings
                (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at, cancelled_at, cancelled_by)
            VALUES
                ({id}, {roomId}, {organizerId}, '週會', 6, tstzrange({start}, {end}, {bounds}), {status}, {DateTime.UtcNow}, {cancelledAt}, {cancelledBy})
            """);

        return id;
    }

    private async Task InsertIdempotencyKeyAsync(Guid organizerId, string key, Guid bookingId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.idempotency_keys (organizer_id, idempotency_key, request_hash, booking_id, created_at)
            VALUES ({organizerId}, {key}, 'hash', {bookingId}, {DateTime.UtcNow})
            """);
    }
}
