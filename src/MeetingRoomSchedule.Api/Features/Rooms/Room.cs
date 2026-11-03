using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Rooms;

public sealed class Room : Entity
{
    private Room()
    {
    }

    public Room(Guid id, string name, int capacity, DateTime createdAt)
    {
        Id = id;
        Name = name;
        Capacity = capacity;
        IsActive = true;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    /// <summary>修改名稱和 Capacity，同時更新 UpdatedAt。</summary>
    public void Update(string name, int capacity, DateTime updatedAt)
    {
        Name = name;
        Capacity = capacity;
        UpdatedAt = updatedAt;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Room 最多能容納的人數（CHECK &gt; 0）。</summary>
    public int Capacity { get; private set; }

    /// <summary>false 表示 Deactivated Room；停用功能另一張 ticket 處理。</summary>
    public bool IsActive { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }
}

public static class RoomErrors
{
    public static Error NotFound(Guid roomId) => Error.NotFound(
        "Rooms.NotFound",
        $"找不到 Room：{roomId}");

    public static Error NameNotUnique(string name) => Error.Conflict(
        "Rooms.NameNotUnique",
        $"已有同名的 Room：{name}");

    public static Error EquipmentCodesNotFound(IEnumerable<string> codes) => Error.Unprocessable(
        "Rooms.EquipmentCodesNotFound",
        $"找不到 Equipment 代碼：{string.Join("、", codes)}");
}
