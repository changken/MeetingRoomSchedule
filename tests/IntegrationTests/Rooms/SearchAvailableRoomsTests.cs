using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;
using IntegrationTests.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using EquipmentEntity = MeetingRoomSchedule.Api.Features.Equipment.Equipment;

namespace IntegrationTests.Rooms;

/// <summary>範例 3.1–3.6：找空房（GET /rooms/available）。</summary>
public sealed class SearchAvailableRoomsTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    // 現在 2026-11-02(一) 09:00 Asia/Taipei
    private static readonly DateTime Now = new(2026, 11, 2, 1, 0, 0, DateTimeKind.Utc);

    // 2026-11-03(二) 10:00–11:00 Asia/Taipei
    private static readonly DateTime Start = new(2026, 11, 3, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddHours(1);

    private readonly IntegrationTestWebAppFactory _factory = factory;

    // 整合測試共用同一個 DB：每個測試用專屬的 Equipment 代碼標記自己的 Room，查詢時一律帶上它
    private sealed record Fixture(string Tag, Guid TagEquipmentId);

    private async Task<Fixture> SetUpAsync()
    {
        _factory.Clock.SetUtcNow(Now);
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Alice", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));

        string tag = $"tag-{Guid.NewGuid():N}";
        Guid equipmentId = await InsertEquipmentAsync(tag);
        return new Fixture(tag, equipmentId);
    }

    private async Task<Guid> InsertEquipmentAsync(string code)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var equipment = new EquipmentEntity(Guid.NewGuid(), code, code);
        dbContext.Equipment.Add(equipment);
        await dbContext.SaveChangesAsync();
        return equipment.Id;
    }

    private async Task<Guid> InsertRoomAsync(Fixture fixture, string name, int capacity, params Guid[] equipmentIds)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var room = new Room(Guid.NewGuid(), $"{fixture.Tag}-{name}", capacity, Now);
        dbContext.Set<Room>().Add(room);
        foreach (Guid equipmentId in equipmentIds.Append(fixture.TagEquipmentId))
        {
            dbContext.Set<RoomEquipment>().Add(new RoomEquipment { RoomId = room.Id, EquipmentId = equipmentId });
        }

        await dbContext.SaveChangesAsync();
        return room.Id;
    }

    private async Task InsertBookingAsync(Guid roomId, DateTime start, DateTime end)
    {
        Employee organizer = await _factory.CreateEmployeeAsync($"{Guid.NewGuid():N}@example.com", "Bob", EmployeeRole.Employee);
        await _factory.InsertBookingAsync(roomId, organizer.Id, start, end, subject: "面試");
    }

    private async Task DeactivateRoomAsync(Guid roomId)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.ExecuteSqlAsync($"UPDATE meeting.rooms SET is_active = false WHERE id = {roomId}");
    }

    private Task<HttpResponseMessage> SearchAsync(
        Fixture fixture, DateTime start, DateTime end, int attendees, params string[] extraEquipment)
    {
        string equipment = string.Join("", extraEquipment.Append(fixture.Tag).Select(c => $"&equipment={c}"));
        return HttpClient.GetAsync(
            $"/rooms/available?start={Uri.EscapeDataString(start.ToString("O", CultureInfo.InvariantCulture))}" +
            $"&end={Uri.EscapeDataString(end.ToString("O", CultureInfo.InvariantCulture))}&attendees={attendees}{equipment}");
    }

    private static async Task<string[]> NamesAsync(HttpResponseMessage response, Fixture fixture)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return [.. body.EnumerateArray().Select(r => r.GetProperty("name").GetString()!.Replace($"{fixture.Tag}-", ""))];
    }

    [Fact]
    public async Task 找空房依Capacity由小到大排序_容量相同依名稱排序_且容量不足的Room不列出()
    {
        Fixture f = await SetUpAsync();
        await InsertRoomAsync(f, "C", 20);
        await InsertRoomAsync(f, "B", 8);
        await InsertRoomAsync(f, "A2", 4);
        await InsertRoomAsync(f, "A1", 4);
        await InsertRoomAsync(f, "Small", 2);

        string[] names = await NamesAsync(await SearchAsync(f, Start, End, 3), f);

        names.ShouldBe(["A1", "A2", "B", "C"]);
    }

    [Fact]
    public async Task 回應包含id_name_capacity_equipments()
    {
        Fixture f = await SetUpAsync();
        Guid roomId = await InsertRoomAsync(f, "B", 8);

        JsonElement body = await (await SearchAsync(f, Start, End, 3)).Content.ReadFromJsonAsync<JsonElement>();

        JsonElement room = body.EnumerateArray().Single();
        room.GetProperty("id").GetGuid().ShouldBe(roomId);
        room.GetProperty("capacity").GetInt32().ShouldBe(8);
        room.GetProperty("equipments").EnumerateArray().Select(e => e.GetProperty("code").GetString())
            .ShouldContain(f.Tag);
    }

    [Fact]
    public async Task 必須具備所有指定的Equipment才列出()
    {
        Fixture f = await SetUpAsync();
        Guid projector = await InsertEquipmentAsync($"projector-{f.Tag}");
        Guid video = await InsertEquipmentAsync($"video-{f.Tag}");
        await InsertRoomAsync(f, "A", 4);
        await InsertRoomAsync(f, "B", 8, projector, video);
        await InsertRoomAsync(f, "C", 20, projector, video);
        await InsertRoomAsync(f, "D", 10, projector);

        string[] names = await NamesAsync(
            await SearchAsync(f, Start, End, 3, $"projector-{f.Tag}", $"video-{f.Tag}"), f);

        names.ShouldBe(["B", "C"]);
    }

    [Fact]
    public async Task 整段Period都要Available_部分時段被佔用的Room不列出_相接不算佔用()
    {
        Fixture f = await SetUpAsync();
        await InsertRoomAsync(f, "A", 4);
        Guid roomB = await InsertRoomAsync(f, "B", 8);
        Guid roomC = await InsertRoomAsync(f, "C", 20);
        // 搜尋 14:00–15:00 Taipei（06:00Z–07:00Z）；B 有 14:30–15:00 的 Booking
        DateTime from = new(2026, 11, 3, 6, 0, 0, DateTimeKind.Utc);
        await InsertBookingAsync(roomB, from.AddMinutes(30), from.AddHours(1));
        // C 的 Booking 在 15:00 開始，與搜尋時段只相接
        await InsertBookingAsync(roomC, from.AddHours(1), from.AddHours(2));

        string[] names = await NamesAsync(await SearchAsync(f, from, from.AddHours(1), 3), f);

        names.ShouldBe(["A", "C"]);
    }

    [Fact]
    public async Task 逾時未報到但釋放排程還沒跑的Booking_搜尋時仍視為佔用()
    {
        // 範例 3.6：現在 09:15:20（Taipei），已過 09:00 Booking 的報到截止點，但背景排程還沒釋放；
        // 搜尋是唯讀，不負責釋放（ADR 0003），所以這間 Room 暫時不列出
        Fixture f = await SetUpAsync();
        Guid roomB = await InsertRoomAsync(f, "B", 8);
        _factory.Clock.SetUtcNow(new DateTime(2026, 11, 2, 1, 15, 20, DateTimeKind.Utc));
        DateTime bookingStart = new(2026, 11, 2, 1, 0, 0, DateTimeKind.Utc);
        await InsertBookingAsync(roomB, bookingStart, bookingStart.AddHours(1));

        // 搜尋 09:30–10:00 Taipei
        string[] names = await NamesAsync(
            await SearchAsync(f, bookingStart.AddMinutes(30), bookingStart.AddHours(1), 3), f);

        names.ShouldBeEmpty();
    }

    [Fact]
    public async Task 已停用的Room不列出_無符合條件時回傳空清單()
    {
        Fixture f = await SetUpAsync();
        await InsertRoomAsync(f, "A", 4);
        Guid roomC = await InsertRoomAsync(f, "C", 20);
        await DeactivateRoomAsync(roomC);

        string[] names = await NamesAsync(await SearchAsync(f, Start, End, 10), f);

        names.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("2026-11-07T02:00:00Z", "2026-11-07T03:00:00Z")] // 週六
    [InlineData("2026-11-03T02:10:00Z", "2026-11-03T03:00:00Z")] // 未對齊 15 分鐘
    public async Task 搜尋條件違反Period規則_回傳400(string start, string end)
    {
        Fixture f = await SetUpAsync();

        HttpResponseMessage response = await SearchAsync(
            f,
            DateTime.Parse(start, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
            DateTime.Parse(end, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
            3);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 人數小於1_回傳400()
    {
        Fixture f = await SetUpAsync();

        (await SearchAsync(f, Start, End, 0)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task 沒有token_回傳401()
    {
        HttpResponseMessage response = await HttpClient.GetAsync("/rooms/available");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
