using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;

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
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven);

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten.AddMinutes(30), Twelve));

        ex.SqlState.ShouldBe(PostgresErrorCodes.ExclusionViolation);
    }

    [Fact]
    public async Task 時段相接不算重疊()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven);

        await Should.NotThrowAsync(() => _factory.InsertBookingAsync(roomId, organizerId, Eleven, Twelve));
    }

    [Fact]
    public async Task 不同Room的時段重疊不衝突()
    {
        (Guid roomA, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        (Guid roomB, _) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomA, organizerId, Ten, Eleven);

        await Should.NotThrowAsync(() => _factory.InsertBookingAsync(roomB, organizerId, Ten, Eleven));
    }

    [Fact]
    public async Task 已取消的Booking不佔位()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        await _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: BookingStatus.Cancelled, cancelledAt: Ten, cancelledBy: organizerId);

        await Should.NotThrowAsync(() => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven));
    }

    [Fact]
    public async Task Period不是半開區間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, bounds: "(]"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task Period是空區間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Ten));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是cancelled卻沒有取消時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: BookingStatus.Cancelled, fillTimestamps: false));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是released卻沒有釋放時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: BookingStatus.Released, fillTimestamps: false));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態是checked_in卻沒有報到時間_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, status: BookingStatus.CheckedIn, fillTimestamps: false));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 狀態不是四種之一_資料庫拒絕()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven, rawStatus: "completed"));

        ex.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task 同一個Organizer重複寫入同一個IdempotencyKey_違反唯一鍵()
    {
        (Guid roomId, Guid organizerId) = await _factory.CreateRoomAndEmployeeAsync();
        Guid bookingA = await _factory.InsertBookingAsync(roomId, organizerId, Ten, Eleven);
        Guid bookingB = await _factory.InsertBookingAsync(roomId, organizerId, Eleven, Twelve);
        await InsertIdempotencyKeyAsync(organizerId, "key-1", bookingA);

        PostgresException ex = await Should.ThrowAsync<PostgresException>(
            () => InsertIdempotencyKeyAsync(organizerId, "key-1", bookingB));

        ex.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task 不同Organizer可以使用同一個IdempotencyKey()
    {
        (Guid roomId, Guid organizerA) = await _factory.CreateRoomAndEmployeeAsync();
        (_, Guid organizerB) = await _factory.CreateRoomAndEmployeeAsync();
        Guid bookingA = await _factory.InsertBookingAsync(roomId, organizerA, Ten, Eleven);
        Guid bookingB = await _factory.InsertBookingAsync(roomId, organizerB, Eleven, Twelve);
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
        indexes.ShouldNotContain("ix_bookings_organizer_id");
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
