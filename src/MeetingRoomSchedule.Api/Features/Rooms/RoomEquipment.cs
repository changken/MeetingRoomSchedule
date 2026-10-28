namespace MeetingRoomSchedule.Api.Features.Rooms;

/// <summary>Room 與 Equipment 的關聯（複合主鍵）。沒有 Booking 規則依賴它，所以不放導覽屬性。</summary>
public sealed class RoomEquipment
{
    public Guid RoomId { get; init; }

    public Guid EquipmentId { get; init; }
}

/// <summary>Room 回應裡的 Equipment（代碼、名稱）。</summary>
public sealed record RoomEquipmentItem(string Code, string Name);
