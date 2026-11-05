using System.Net;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.DemoOperations;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MeetingRoomSchedule.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static IntegrationTests.Bookings.BookingTestHelpers;

namespace IntegrationTests.DemoOperations;

/// <summary>每日重置 POST /demo/reset：受密鑰保護，清掉所有 Booking 與 idempotency keys 並還原 seed。</summary>
public sealed class DemoResetTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory), IAsyncLifetime
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    private const string SecretHeader = "X-Demo-Reset-Secret";

    private static readonly string[] SeedRoomNames = ["小會議室 A", "中會議室 B", "大會議廳 C"];
    private static readonly string[] SeedEquipmentCodes = ["whiteboard", "projector", "video-conference"];

    // seed 與重置會把資料留在共用的 DB，每個測試前後都清掉，避免影響其他測試
    public Task InitializeAsync() => CleanAsync();

    public Task DisposeAsync() => CleanAsync();

    private async Task CleanAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.idempotency_keys");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.bookings");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.rooms WHERE name = ANY({SeedRoomNames})");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.equipment WHERE code = ANY({SeedEquipmentCodes})");
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.employees WHERE lower(email) LIKE '%@demo.example.com'");
    }

    private async Task<HttpResponseMessage> ResetAsync(string? secret)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/demo/reset");
        if (secret is not null)
        {
            request.Headers.Add(SecretHeader, secret);
        }

        return await HttpClient.SendAsync(request);
    }

    // 先套用一次 seed，模擬「demo 已被訪客玩過」的起點
    private async Task ApplySeedAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().ApplyAsync();
    }

    [Fact]
    public async Task 沒有帶密鑰時回404()
    {
        HttpResponseMessage response = await ResetAsync(null);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 密鑰錯誤時回404且不動資料()
    {
        await ApplySeedAsync();

        HttpResponseMessage response = await ResetAsync("wrong-secret");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.Bookings.CountAsync()).ShouldBe(3); // seed 的 Booking 沒被動到
    }

    [Fact]
    public async Task 部署沒有設定密鑰時_即使帶空密鑰也回404()
    {
        using WebApplicationFactory<Program> unconfigured = _factory.WithWebHostBuilder(b => b.UseSetting("DemoReset:Secret", ""));
        using HttpClient client = unconfigured.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/demo/reset");
        request.Headers.Add(SecretHeader, "");

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task 非Demo環境即使密鑰正確也回404且不動資料()
    {
        await ApplySeedAsync();
        using WebApplicationFactory<Program> production = _factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        using HttpClient client = production.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/demo/reset");
        request.Headers.Add(SecretHeader, IntegrationTestWebAppFactory.DemoResetSecret);

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await db.Bookings.CountAsync()).ShouldBe(3);
    }

    [Fact]
    public async Task Testing環境密鑰正確時可以重置()
    {
        await ApplySeedAsync();
        using WebApplicationFactory<Program> testing = _factory.WithWebHostBuilder(b => b.UseEnvironment("Testing"));
        using HttpClient client = testing.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/demo/reset");
        request.Headers.Add(SecretHeader, IntegrationTestWebAppFactory.DemoResetSecret);

        HttpResponseMessage response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task 重置後_訪客新增的Room與Equipment被刪除_seed的保留()
    {
        await ApplySeedAsync();
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.rooms (id, name, capacity, is_active, created_at, updated_at)
                VALUES ({Guid.NewGuid()}, '訪客的房間', 5, true, now(), now())
                """);
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO meeting.equipment (id, code, name) VALUES ({Guid.NewGuid()}, 'visitor-gear', '訪客的設備')");
        }

        HttpResponseMessage response = await ResetAsync(IntegrationTestWebAppFactory.DemoResetSecret);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using IServiceScope check = _factory.Services.CreateScope();
        ApplicationDbContext verify = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await verify.Rooms.Select(r => r.Name).ToListAsync()).ShouldBe(SeedRoomNames, ignoreOrder: true);
        (await verify.Equipment.Select(e => e.Code).ToListAsync()).ShouldBe(SeedEquipmentCodes, ignoreOrder: true);
    }

    [Fact]
    public async Task 密鑰正確時_清除舊Booking與idempotency_keys並還原Room_Equipment與seed_Booking()
    {
        _factory.Clock.SetUtcNow(ExampleNow); // 2026-11-02（一）09:00 Asia/Taipei
        await ApplySeedAsync();

        // 弄亂 demo：多一筆 Booking 加 idempotency key、停用 Room 並改容量、刪掉 Equipment 關聯、改 Employee 名稱
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var bookingId = Guid.NewGuid();
            DateTime start = ExampleNow.AddDays(3);
            DateTime end = start.AddHours(1);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.bookings (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at)
                SELECT {bookingId}, r.id, e.id, '訪客亂訂', 1, tstzrange({start}, {end}, '[)'), 'confirmed', {ExampleNow}
                FROM meeting.rooms r, meeting.employees e
                WHERE r.name = '小會議室 A' AND e.display_name = 'Alice' AND lower(e.email) LIKE '%@demo.example.com'
                """);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.idempotency_keys (organizer_id, idempotency_key, request_hash, booking_id, created_at)
                SELECT organizer_id, 'key-1', 'hash', id, {ExampleNow} FROM meeting.bookings WHERE id = {bookingId}
                """);
            await db.Database.ExecuteSqlAsync($"UPDATE meeting.rooms SET is_active = false, capacity = 1 WHERE name = '中會議室 B'");
            await db.Database.ExecuteSqlAsync(
                $"DELETE FROM meeting.room_equipment WHERE room_id = (SELECT id FROM meeting.rooms WHERE name = '大會議廳 C')");
            await db.Database.ExecuteSqlAsync(
                $"UPDATE meeting.employees SET display_name = '被改掉' WHERE display_name = 'Bob' AND email LIKE '%@demo.example.com'");
        }

        HttpResponseMessage response = await ResetAsync(IntegrationTestWebAppFactory.DemoResetSecret);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using IServiceScope check = _factory.Services.CreateScope();
        ApplicationDbContext verify = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        List<Booking> bookings = await verify.Bookings.AsNoTracking().ToListAsync();
        bookings.Count.ShouldBe(3);
        bookings.ShouldNotContain(b => b.Subject == "訪客亂訂");
        // seed Booking 相對於「現在」：現在是週一，出現在明天 11-03
        bookings.ShouldAllBe(b => b.Period.LowerBound > ExampleNow && b.Period.LowerBound < ExampleNow.AddDays(2));
        (await verify.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM meeting.idempotency_keys").SingleAsync()).ShouldBe(0);

        List<Room> rooms = await verify.Rooms.AsNoTracking().Where(r => SeedRoomNames.Contains(r.Name)).ToListAsync();
        rooms.ShouldAllBe(r => r.IsActive);
        rooms.Single(r => r.Name == "中會議室 B").Capacity.ShouldBe(8);
        Guid roomCId = rooms.Single(r => r.Name == "大會議廳 C").Id;
        int equipmentOfC = await verify.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM meeting.room_equipment WHERE room_id = {roomCId}")
            .SingleAsync();
        equipmentOfC.ShouldBe(2);

        Employee bob = await verify.Employees.AsNoTracking().SingleAsync(e => e.Email == "bob@demo.example.com");
        bob.DisplayName.ShouldBe("Bob");
    }

    [Fact]
    public async Task 密鑰正確時_保留Employee已連結的auth_user_id()
    {
        await ApplySeedAsync();
        var linked = Guid.NewGuid();
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            ApplicationDbContext db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE meeting.employees SET auth_user_id = {linked} WHERE display_name = 'Alice' AND email LIKE '%@demo.example.com'");
        }

        HttpResponseMessage response = await ResetAsync(IntegrationTestWebAppFactory.DemoResetSecret);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using IServiceScope check = _factory.Services.CreateScope();
        ApplicationDbContext verify = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Employee alice = await verify.Employees.AsNoTracking().SingleAsync(e => e.Email == "alice@demo.example.com");
        alice.AuthUserId.ShouldBe(linked);
    }
}
