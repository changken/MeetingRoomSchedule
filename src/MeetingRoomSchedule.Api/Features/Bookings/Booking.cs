using MeetingRoomSchedule.Api.Common;
using NpgsqlTypes;

namespace MeetingRoomSchedule.Api.Features.Bookings;

public enum BookingStatus
{
    Confirmed = 0,
    CheckedIn = 1,
    Cancelled = 2,
    Released = 3
}

/// <summary>BookingStatus 與 DB／API 共用的小寫文字（checked_in 含底線）互轉。</summary>
public static class BookingStatusText
{
    public static string ToText(this BookingStatus status) => status switch
    {
        BookingStatus.Confirmed => "confirmed",
        BookingStatus.CheckedIn => "checked_in",
        BookingStatus.Cancelled => "cancelled",
        BookingStatus.Released => "released",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static BookingStatus FromText(string text) => text switch
    {
        "confirmed" => BookingStatus.Confirmed,
        "checked_in" => BookingStatus.CheckedIn,
        "cancelled" => BookingStatus.Cancelled,
        "released" => BookingStatus.Released,
        _ => throw new ArgumentOutOfRangeException(nameof(text), text, null)
    };
}

/// <summary>Booking 跨功能共用的規則常數。</summary>
public static class BookingRules
{
    /// <summary>報到時窗開始：開始前 10 分鐘（含）。報到寫入路徑和規則參數端點共用。</summary>
    public static readonly TimeSpan CheckInOpensBefore = TimeSpan.FromMinutes(10);

    /// <summary>報到截止點：開始後 15 分鐘（不含）。報到、取消、釋放共用同一個截止點。</summary>
    public static readonly TimeSpan CheckInDeadline = TimeSpan.FromMinutes(15);

    /// <summary>開放時間與「當天」一律以 Asia/Taipei 判斷（無日光節約時間），與請求帶的時區位移無關。</summary>
    public static readonly TimeZoneInfo TaipeiTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    /// <summary>Asia/Taipei 某一天的 00:00 換算成 UTC；查詢的日期範圍 [from, to) 用它取得邊界。</summary>
    public static DateTime TaipeiMidnightUtc(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), TaipeiTimeZone);
}

public sealed class Booking : Entity
{
    private Booking()
    {
    }

    /// <summary>建立一筆 Confirmed 的 Booking；start、end 必須是 UTC。</summary>
    public Booking(
        Guid id,
        Guid roomId,
        Guid organizerId,
        string subject,
        int expectedAttendees,
        DateTime start,
        DateTime end,
        DateTime createdAt)
    {
        Id = id;
        RoomId = roomId;
        OrganizerId = organizerId;
        Subject = subject;
        ExpectedAttendees = expectedAttendees;
        // Period 一律是半開區間 [start, end)
        Period = new NpgsqlRange<DateTime>(start, true, end, false);
        Status = BookingStatus.Confirmed;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid RoomId { get; private set; }

    public Guid OrganizerId { get; private set; }

    public string Subject { get; private set; } = string.Empty;

    public int ExpectedAttendees { get; private set; }

    /// <summary>[start, end)，DB 存 tstzrange（UTC）。</summary>
    public NpgsqlRange<DateTime> Period { get; private set; }

    public BookingStatus Status { get; private set; }

    public DateTime CreatedAt { get; private set; }

    // 以下欄位由報到、取消、釋放的 ticket 才會寫入；先用 init 讓 EF 能讀取，到時再改成 private set
    public DateTime? CheckedInAt { get; init; }

    public DateTime? CancelledAt { get; init; }

    public Guid? CancelledBy { get; init; }

    public string? CancelReason { get; init; }

    public DateTime? ReleasedAt { get; init; }
}

/// <summary>409 回應附上的衝突 Booking：Period、Subject、Organizer。</summary>
public sealed record ConflictingBooking(
    Guid Id,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Subject,
    ConflictingOrganizer Organizer);

public sealed record ConflictingOrganizer(Guid Id, string DisplayName);

public static class BookingErrors
{
    public static Error RoomDeactivated() => Error.Unprocessable(
        "Bookings.RoomDeactivated",
        "會議室已停用");

    /// <summary>時段重疊（DB exclusion constraint 擋下）；conflicting 為搶到該時段的 Booking，查不到時為 null。</summary>
    public static Error Overlap(ConflictingBooking? conflicting) => conflicting is null
        ? Error.Conflict("Bookings.Overlap", "該時段已被預約")
        : new ConflictError("Bookings.Overlap", "該時段已被預約", "conflictingBooking", conflicting);

    public static Error AttendeesExceedCapacity(int expectedAttendees, int capacity) => Error.Unprocessable(
        "Bookings.AttendeesExceedCapacity",
        $"預計人數 {expectedAttendees} 超過容量 {capacity}");

    public static Error NotFound(Guid id) => Error.NotFound(
        "Bookings.NotFound",
        $"找不到預約 {id}");

    public static Error NotOrganizer() => Error.Forbidden(
        "Bookings.NotOrganizer",
        "只有 Organizer 本人可以執行此操作");

    public static Error AlreadyReleased() => Error.Conflict(
        "Bookings.AlreadyReleased",
        "預約已被釋放");

    /// <summary>已取消或已報到的 Booking 不能再報到，訊息附上目前狀態。</summary>
    public static Error NotCheckInable(BookingStatus status) => new ConflictError(
        "Bookings.NotCheckInable",
        $"預約目前狀態為 {status.ToText()}，無法報到",
        "currentStatus",
        status.ToText());

    /// <summary>from、to 為 Asia/Taipei 的 HH:mm。</summary>
    public static Error CheckInNotOpen(string from, string to) => Error.Conflict(
        "Bookings.CheckInNotOpen",
        $"尚未到報到時間，報到時間是 {from}–{to}");

    public static Error CheckInWindowClosed() => Error.Conflict(
        "Bookings.CheckInWindowClosed",
        "已超過報到時間");

    public static Error IdempotencyKeyConflict() => Error.Unprocessable(
        "Bookings.IdempotencyKeyConflict",
        "Idempotency-Key 已用於不同的請求");

    public static Error CancelForbidden() => Error.Forbidden(
        "Bookings.CancelForbidden",
        "只有 Organizer 或 Admin 可以取消預約");

    public static Error CancelReasonRequired() => Error.Problem(
        "Bookings.CancelReasonRequired",
        "Admin 取消別人的預約必須填寫原因");

    /// <summary>取消被拒（0 筆更新）：依目前狀態回 409 並附上 currentStatus。</summary>
    public static Error CancelRejected(BookingStatus current) => current switch
    {
        BookingStatus.CheckedIn => new ConflictError(
            "Bookings.AlreadyCheckedIn", "已報到的預約不能取消", "currentStatus", current.ToText()),
        BookingStatus.Released => new ConflictError(
            "Bookings.AlreadyReleased", "預約已被釋放", "currentStatus", current.ToText()),
        _ => new ConflictError(
            "Bookings.NotConfirmed", $"預約目前狀態為 {current.ToText()}，不能取消", "currentStatus", current.ToText())
    };

    public static Error CannotRescheduleStarted() => Error.Conflict(
        "Bookings.CannotRescheduleStarted",
        "已經開始的預約不能改期");

    public static Error CannotRescheduleCheckedIn() => Error.Conflict(
        "Bookings.CannotRescheduleCheckedIn",
        "已報到的預約不能改期");

    /// <summary>Cancelled、Released 的 Booking 不能改期；附上目前狀態。</summary>
    public static Error CannotRescheduleInactive(BookingStatus status) => new ConflictError(
        "Bookings.CannotRescheduleInactive",
        status == BookingStatus.Released ? "預約已被釋放" : $"預約目前狀態為 {status.ToText()}，不能改期",
        "currentStatus",
        status.ToText());
}
