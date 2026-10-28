namespace MeetingRoomSchedule.Api.Features.Bookings;

/// <summary>建立 Booking 的冪等紀錄；主鍵是 (OrganizerId, Key)，重試時回傳 BookingId 對應的原本那筆（ADR 0005）。</summary>
public sealed class IdempotencyKey
{
    private IdempotencyKey()
    {
    }

    public IdempotencyKey(Guid organizerId, string key, string requestHash, Guid bookingId, DateTime createdAt)
    {
        OrganizerId = organizerId;
        Key = key;
        RequestHash = requestHash;
        BookingId = bookingId;
        CreatedAt = createdAt;
    }

    public Guid OrganizerId { get; private set; }

    public string Key { get; private set; } = string.Empty;

    public string RequestHash { get; private set; } = string.Empty;

    public Guid BookingId { get; private set; }

    public DateTime CreatedAt { get; private set; }
}
