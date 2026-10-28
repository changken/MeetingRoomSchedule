using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace IntegrationTests.Bookings;

public sealed class NoShowReleaseTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Start = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 已過截止點且未報到的ConfirmedBooking被釋放並記錄釋放時間()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        Guid bookingId = await InsertBookingAsync(roomId, organizerId, "confirmed");
        DateTime now = Start.AddMinutes(15);
        _factory.Clock.SetUtcNow(now);

        int released = await ReleaseAsync(roomId);

        released.ShouldBe(1);
        Booking booking = await GetBookingAsync(bookingId);
        booking.Status.ShouldBe(BookingStatus.Released);
        booking.ReleasedAt.ShouldBe(now);
    }

    [Fact]
    public async Task 未過截止點的ConfirmedBooking不會被釋放()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        Guid bookingId = await InsertBookingAsync(roomId, organizerId, "confirmed");
        _factory.Clock.SetUtcNow(Start.AddMinutes(15).AddTicks(-1));

        int released = await ReleaseAsync(roomId);

        released.ShouldBe(0);
        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task CheckedIn的Booking不會被釋放()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        Guid bookingId = await InsertBookingAsync(roomId, organizerId, "checked_in");
        _factory.Clock.SetUtcNow(Start.AddHours(1));

        int released = await ReleaseAsync(roomId);

        released.ShouldBe(0);
        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.CheckedIn);
    }

    [Fact]
    public async Task 只針對指定Room釋放時_其他Room的逾時預約不受影響()
    {
        (Guid roomA, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        (Guid roomB, _) = await CreateRoomAndEmployeeAsync();
        Guid bookingA = await InsertBookingAsync(roomA, organizerId, "confirmed");
        Guid bookingB = await InsertBookingAsync(roomB, organizerId, "confirmed");
        _factory.Clock.SetUtcNow(Start.AddMinutes(20));

        await ReleaseAsync(roomA);

        (await GetBookingAsync(bookingA)).Status.ShouldBe(BookingStatus.Released);
        (await GetBookingAsync(bookingB)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task 不指定Room時釋放所有Room的逾時預約()
    {
        (Guid roomA, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        (Guid roomB, _) = await CreateRoomAndEmployeeAsync();
        Guid bookingA = await InsertBookingAsync(roomA, organizerId, "confirmed");
        Guid bookingB = await InsertBookingAsync(roomB, organizerId, "confirmed");
        _factory.Clock.SetUtcNow(Start.AddMinutes(20));

        await ReleaseAsync(null);

        (await GetBookingAsync(bookingA)).Status.ShouldBe(BookingStatus.Released);
        (await GetBookingAsync(bookingB)).Status.ShouldBe(BookingStatus.Released);
    }

    [Fact]
    public async Task 在呼叫端的交易內釋放_回滾後不生效()
    {
        (Guid roomId, Guid organizerId) = await CreateRoomAndEmployeeAsync();
        Guid bookingId = await InsertBookingAsync(roomId, organizerId, "confirmed");
        _factory.Clock.SetUtcNow(Start.AddMinutes(20));

        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync();
            INoShowReleaser releaser = scope.ServiceProvider.GetRequiredService<INoShowReleaser>();
            (await releaser.ReleaseOverdueAsync(roomId)).ShouldBe(1);
            await transaction.RollbackAsync();
        }

        (await GetBookingAsync(bookingId)).Status.ShouldBe(BookingStatus.Confirmed);
    }

    private async Task<int> ReleaseAsync(Guid? roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        INoShowReleaser releaser = scope.ServiceProvider.GetRequiredService<INoShowReleaser>();
        return await releaser.ReleaseOverdueAsync(roomId);
    }

    private async Task<Booking> GetBookingAsync(Guid id)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await dbContext.Set<Booking>().AsNoTracking().SingleAsync(b => b.Id == id);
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

    /// <summary>用 raw SQL 寫入指定狀態的 Booking（Start 起 1 小時）；checked_in 需要同時帶 checked_in_at。</summary>
    private async Task<Guid> InsertBookingAsync(Guid roomId, Guid organizerId, string status)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid();
        DateTime end = Start.AddHours(1);
        DateTime? checkedInAt = status == "checked_in" ? Start : null;

        await dbContext.Database.ExecuteSqlAsync($"""
            INSERT INTO meeting.bookings
                (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at, checked_in_at)
            VALUES
                ({id}, {roomId}, {organizerId}, 'x', 1, tstzrange({Start}, {end}, '[)'), {status}, {Start}, {checkedInAt})
            """);

        return id;
    }
}
