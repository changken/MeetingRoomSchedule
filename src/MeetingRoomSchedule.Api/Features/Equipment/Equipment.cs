using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Equipment;

public sealed class Equipment : Entity
{
    private Equipment()
    {
    }

    public Equipment(Guid id, string code, string name)
    {
        Id = id;
        Code = code;
        Name = name;
    }

    public Guid Id { get; private set; }

    /// <summary>找空房時用的代碼，唯一，建立後不能改。</summary>
    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public void Rename(string name) => Name = name;
}

public static class EquipmentErrors
{
    public static Error NotFound(Guid id) => Error.NotFound(
        "Equipment.NotFound",
        $"找不到 Equipment '{id}'");

    public static Error CodeNotUnique(string code) => Error.Conflict(
        "Equipment.CodeNotUnique",
        $"Equipment 代碼 '{code}' 已存在");

    public static Error InUse(Guid id) => Error.Conflict(
        "Equipment.InUse",
        $"Equipment '{id}' 還有 Room 在使用，不能刪除");
}
