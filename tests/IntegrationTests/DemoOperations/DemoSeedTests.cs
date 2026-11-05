using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.DemoOperations;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.DemoOperations;

/// <summary>Demo seed：examples.md 共用前提的 Room、Equipment、Employee 與相對於「現在」的 Booking。</summary>
public sealed class DemoSeedTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory), IAsyncLifetime
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private static readonly string[] SeedRoomNames = ["小會議室 A", "中會議室 B", "大會議廳 C"];
    private static readonly string[] SeedEquipmentCodes = ["whiteboard", "projector", "video-conference"];

    private async Task ApplySeedAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().ApplyAsync();
    }

    // seed 資料會留在共用的 DB，每個測試前後都清掉，避免影響其他測試
    public Task InitializeAsync() => CleanAsync();

    public Task DisposeAsync() => CleanAsync();

    private async Task CleanAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlAsync(
            $"DELETE FROM meeting.bookings WHERE room_id IN (SELECT id FROM meeting.rooms WHERE name = ANY({SeedRoomNames}))");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.rooms WHERE name = ANY({SeedRoomNames})");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.equipment WHERE code = ANY({SeedEquipmentCodes})");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.employees WHERE lower(email) LIKE '%@demo.example.com'");
    }

    private async Task<(int Rooms, int Equipment, int RoomEquipment, int Employees, int Bookings)> CountsAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return (
            await db.Rooms.CountAsync(),
            await db.Equipment.CountAsync(),
            await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM meeting.room_equipment").SingleAsync(),
            await db.Employees.CountAsync(),
            await db.Bookings.CountAsync());
    }

    private async Task<List<Booking>> SeedBookingsAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Bookings.AsNoTracking()
            .Where(b => db.Rooms.Any(r => r.Id == b.RoomId && SeedRoomNames.Contains(r.Name)))
            .ToListAsync();
    }

    private static DateTimeOffset ToTaipei(DateTime utc) =>
        TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeSpan.Zero), BookingRules.TaipeiTimeZone);

    [Fact]
    public async Task 套用seed後_建立三間Room與其Equipment()
    {
        await ApplySeedAsync();

        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        List<Room> rooms = await db.Rooms.AsNoTracking().Where(r => SeedRoomNames.Contains(r.Name)).ToListAsync();
        var codesByRoom = (await (
                from re in db.Set<RoomEquipment>()
                join e in db.Equipment on re.EquipmentId equals e.Id
                select new { re.RoomId, e.Code }).ToListAsync())
            .GroupBy(x => x.RoomId)
            .ToDictionary(g => g.Key, g => string.Join(",", g.Select(x => x.Code).Order()));

        string Codes(string roomName) => codesByRoom[rooms.Single(r => r.Name == roomName).Id];

        rooms.Count.ShouldBe(3);
        rooms.ShouldAllBe(r => r.IsActive);
        rooms.Single(r => r.Name == "小會議室 A").Capacity.ShouldBe(4);
        Codes("小會議室 A").ShouldBe("whiteboard");
        rooms.Single(r => r.Name == "中會議室 B").Capacity.ShouldBe(8);
        Codes("中會議室 B").ShouldBe("projector,video-conference");
        rooms.Single(r => r.Name == "大會議廳 C").Capacity.ShouldBe(20);
        Codes("大會議廳 C").ShouldBe("projector,video-conference");
    }

    [Fact]
    public async Task 套用seed後_建立Alice_Bob_Carol為Employee且Dave為Admin_auth_user_id為空()
    {
        await ApplySeedAsync();

        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        List<Employee> employees = await db.Employees.AsNoTracking()
            .Where(e => EF.Functions.Like(e.Email, "%@demo.example.com")).ToListAsync();

        employees.Count.ShouldBe(4);
        foreach (string name in new[] { "Alice", "Bob", "Carol" })
        {
            Employee e = employees.Single(x => x.DisplayName == name);
            e.Role.ShouldBe(EmployeeRole.Employee);
            e.AuthUserId.ShouldBeNull();
        }

        Employee dave = employees.Single(x => x.DisplayName == "Dave");
        dave.Role.ShouldBe(EmployeeRole.Admin);
        dave.AuthUserId.ShouldBeNull();
    }

    [Fact]
    public async Task 連續套用兩次seed_各類資料筆數不變()
    {
        await ApplySeedAsync();
        (int Rooms, int Equipment, int RoomEquipment, int Employees, int Bookings) first = await CountsAsync();

        await ApplySeedAsync();
        (int Rooms, int Equipment, int RoomEquipment, int Employees, int Bookings) second = await CountsAsync();

        second.ShouldBe(first);
        (await SeedBookingsAsync()).ShouldNotBeEmpty();
    }

    [Fact]
    public async Task 重複套用seed_保留已連結的auth_user_id()
    {
        await ApplySeedAsync();
        var linked = Guid.NewGuid();
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE meeting.employees SET auth_user_id = {linked} WHERE display_name = 'Alice' AND email LIKE '%@demo.example.com'");
        }

        await ApplySeedAsync();

        using IServiceScope check = _factory.Services.CreateScope();
        ApplicationDbContext verify = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Employee alice = await verify.Employees.AsNoTracking()
            .SingleAsync(e => e.DisplayName == "Alice" && EF.Functions.Like(e.Email, "%@demo.example.com"));
        alice.AuthUserId.ShouldBe(linked);
    }

    [Fact]
    public async Task seed的Booking相對於現在_對齊Slot且落在平日OpeningHours內()
    {
        _factory.Clock.SetUtcNow(ExampleNow); // 2026-11-02（一）09:00 Asia/Taipei
        await ApplySeedAsync();

        List<Booking> bookings = await SeedBookingsAsync();

        bookings.ShouldNotBeEmpty();
        foreach (Booking b in bookings)
        {
            b.Status.ShouldBe(BookingStatus.Confirmed);
            DateTimeOffset start = ToTaipei(b.Period.LowerBound);
            DateTimeOffset end = ToTaipei(b.Period.UpperBound);

            (start.TimeOfDay.Ticks % TimeSpan.FromMinutes(15).Ticks).ShouldBe(0);
            (end.TimeOfDay.Ticks % TimeSpan.FromMinutes(15).Ticks).ShouldBe(0);
            start.Date.ShouldBe(end.Date);
            start.DayOfWeek.ShouldNotBe(DayOfWeek.Saturday);
            start.DayOfWeek.ShouldNotBe(DayOfWeek.Sunday);
            start.TimeOfDay.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromHours(8));
            end.TimeOfDay.ShouldBeLessThanOrEqualTo(TimeSpan.FromHours(20));
            b.Period.LowerBound.ShouldBeGreaterThan(ExampleNow);
        }

        // 現在是週一，seed 的 Booking 要出現在「明天」11-03
        bookings.ShouldContain(b => ToTaipei(b.Period.LowerBound).Date == new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Unspecified));
    }

    [Fact]
    public async Task 現在是週五_seed的Booking排在下週一()
    {
        _factory.Clock.SetUtcNow(new DateTime(2026, 11, 6, 1, 0, 0, DateTimeKind.Utc)); // 11-06（五）09:00 Asia/Taipei
        await ApplySeedAsync();

        List<Booking> bookings = await SeedBookingsAsync();

        bookings.ShouldNotBeEmpty();
        bookings.ShouldAllBe(b => ToTaipei(b.Period.LowerBound).DayOfWeek == DayOfWeek.Monday);
    }

}
