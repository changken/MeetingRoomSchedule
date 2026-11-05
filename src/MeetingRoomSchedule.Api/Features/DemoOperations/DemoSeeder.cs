using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MeetingRoomSchedule.Api.Features.DemoOperations;

/// <summary>
/// Demo seed：examples.md 共用前提的 Room、Equipment、Employee，加上相對於「現在」的 Booking。
/// 全部用 upsert，可重複套用；Employee 不動 auth_user_id（保留已連結的 Account）。
/// 與呼叫端共用同一個 DbContext：外面已開交易就加入該交易（每日重置用），否則自己開一個。
/// </summary>
public sealed class DemoSeeder(
    ApplicationDbContext db, IDateTimeProvider dateTimeProvider, IConfiguration configuration)
{
    // Email 網域由部署設定（DemoSeed:EmailDomain）決定，要和 Supabase 建好的 Demo 帳號一致，登入時才連結得上
    private static readonly string[] SeedEmployeeNames = ["alice", "bob", "carol", "dave"];

    private readonly string[] SeedEmployeeEmails = SeedEmployeeNames
        .Select(name => $"{name}@{configuration["DemoSeed:EmailDomain"] ?? "demo.example.com"}")
        .ToArray();

    // Equipment 以 code、Room 以 name 為 key；upsert 與重置時刪除「非 seed」的資料共用這兩份清單
    private static readonly (string Code, string Name)[] SeedEquipment =
        [("whiteboard", "白板"), ("projector", "投影機"), ("video-conference", "視訊設備")];

    private static readonly (string Name, int Capacity, string[] Codes)[] SeedRooms =
    [
        ("小會議室 A", 4, ["whiteboard"]),
        ("中會議室 B", 8, ["projector", "video-conference"]),
        ("大會議廳 C", 20, ["projector", "video-conference"])
    ];

    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        // await using：中途丟例外時也會釋放自己開的交易（未 commit 即回滾）
        await using IDbContextTransaction? ownTransaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        var now = DateTime.SpecifyKind(dateTimeProvider.UtcNow, DateTimeKind.Utc);

        await UpsertEmployeesAsync(now, cancellationToken);
        await UpsertEquipmentAndRoomsAsync(now, cancellationToken);
        await InsertBookingsAsync(now, cancellationToken);

        if (ownTransaction is not null)
        {
            await ownTransaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// 每日重置用：刪除訪客新增的 Room 與 Equipment，回到 seed 的樣子（demo 資料可丟棄，保留歷史是 prod 的事）。
    /// 呼叫前必須已清掉 Booking（FK 指向 rooms）；room_equipment 會跟著 Room／Equipment 一起 cascade 刪除。
    /// </summary>
    public async Task DeleteNonSeedCatalogAsync(CancellationToken cancellationToken = default)
    {
        string[] roomNames = SeedRooms.Select(r => r.Name).ToArray();
        string[] equipmentCodes = SeedEquipment.Select(e => e.Code).ToArray();

        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.rooms WHERE name <> ALL({roomNames})", cancellationToken);
        await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.equipment WHERE code <> ALL({equipmentCodes})", cancellationToken);
    }

    // 以 lower(email) 為 key；衝突時只更新名稱與角色，不碰 auth_user_id
    private async Task UpsertEmployeesAsync(DateTime now, CancellationToken ct)
    {
        (string Email, string Name, string Role)[] employees =
        [
            (SeedEmployeeEmails[0], "Alice", "employee"),
            (SeedEmployeeEmails[1], "Bob", "employee"),
            (SeedEmployeeEmails[2], "Carol", "employee"),
            (SeedEmployeeEmails[3], "Dave", "admin")
        ];

        foreach ((string email, string name, string role) in employees)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.employees (id, email, display_name, role, auth_user_id, created_at)
                VALUES ({Guid.NewGuid()}, {email}, {name}, {role}, NULL, {now})
                ON CONFLICT (lower(email)) DO UPDATE SET display_name = EXCLUDED.display_name, role = EXCLUDED.role
                """, ct);
        }
    }

    // Equipment 以 code、Room 以 name 為 key；Room 還原成啟用，並重設 Equipment 關聯
    private async Task UpsertEquipmentAndRoomsAsync(DateTime now, CancellationToken ct)
    {
        foreach ((string code, string name) in SeedEquipment)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.equipment (id, code, name) VALUES ({Guid.NewGuid()}, {code}, {name})
                ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name
                """, ct);
        }

        foreach ((string name, int capacity, string[] codes) in SeedRooms)
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.rooms (id, name, capacity, is_active, created_at, updated_at)
                VALUES ({Guid.NewGuid()}, {name}, {capacity}, true, {now}, {now})
                ON CONFLICT (name) DO UPDATE
                SET capacity = EXCLUDED.capacity, is_active = true, updated_at = EXCLUDED.updated_at
                """, ct);

            await db.Database.ExecuteSqlAsync(
                $"DELETE FROM meeting.room_equipment WHERE room_id = (SELECT id FROM meeting.rooms WHERE name = {name})", ct);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.room_equipment (room_id, equipment_id)
                SELECT r.id, e.id FROM meeting.rooms r, meeting.equipment e
                WHERE r.name = {name} AND e.code = ANY({codes})
                """, ct);
        }
    }

    // 明天（週六、日順延到週一，以 Asia/Taipei 判斷）的三筆 Booking，整點對齊 Slot、在 08:00–20:00 內。
    // 用固定 id 加 DO NOTHING：重複套用不會新增；若時段已被別的 Booking 佔用（exclusion constraint），也只是略過
    private async Task InsertBookingsAsync(DateTime now, CancellationToken ct)
    {
        DateTime day = TimeZoneInfo.ConvertTimeFromUtc(now, BookingRules.TaipeiTimeZone).Date.AddDays(1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            day = day.AddDays(1);
        }

        (string Id, string Room, string Organizer, string Subject, int Attendees, int StartHour, int EndHour)[] bookings =
        [
            ("5eed0000-0000-4000-8000-000000000001", "中會議室 B", SeedEmployeeEmails[0], "週會", 6, 10, 11),
            ("5eed0000-0000-4000-8000-000000000002", "小會議室 A", SeedEmployeeEmails[1], "一對一", 2, 14, 15),
            ("5eed0000-0000-4000-8000-000000000003", "大會議廳 C", SeedEmployeeEmails[2], "部門大會", 15, 9, 11)
        ];

        foreach ((string id, string room, string organizer, string subject, int attendees, int startHour, int endHour) in bookings)
        {
            DateTime start = TimeZoneInfo.ConvertTimeToUtc(day.AddHours(startHour), BookingRules.TaipeiTimeZone);
            DateTime end = TimeZoneInfo.ConvertTimeToUtc(day.AddHours(endHour), BookingRules.TaipeiTimeZone);

            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO meeting.bookings
                    (id, room_id, organizer_id, subject, expected_attendees, period, status, created_at)
                SELECT {Guid.Parse(id)}, r.id, e.id, {subject}, {attendees}, tstzrange({start}, {end}, '[)'), 'confirmed', {now}
                FROM meeting.rooms r, meeting.employees e
                WHERE r.name = {room} AND lower(e.email) = {organizer}
                ON CONFLICT DO NOTHING
                """, ct);
        }
    }
}
