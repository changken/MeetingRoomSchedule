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

public static class BookingErrors
{
    public static Error RoomDeactivated() => Error.Unprocessable(
        "Bookings.RoomDeactivated",
        "會議室已停用");

    public static Error AttendeesExceedCapacity(int expectedAttendees, int capacity) => Error.Unprocessable(
        "Bookings.AttendeesExceedCapacity",
        $"預計人數 {expectedAttendees} 超過容量 {capacity}");

    public static Error IdempotencyKeyConflict() => Error.Unprocessable(
        "Bookings.IdempotencyKeyConflict",
        "Idempotency-Key 已用於不同的請求");
}
