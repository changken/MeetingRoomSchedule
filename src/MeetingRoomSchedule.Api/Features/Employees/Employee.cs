using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Employees;

public enum EmployeeRole
{
    Employee = 0,
    Admin = 1
}

public sealed class Employee : Entity
{
    private Employee()
    {
    }

    public Employee(
        Guid id,
        string email,
        string displayName,
        EmployeeRole role,
        Guid? authUserId,
        DateTime createdAt)
    {
        Id = id;
        Email = email;
        DisplayName = displayName;
        Role = role;
        AuthUserId = authUserId;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public EmployeeRole Role { get; private set; }

    /// <summary>Supabase 的使用者 id（JWT 的 sub）；不加 FK 指向 auth.users（ADR 0004）。</summary>
    public Guid? AuthUserId { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>第一次登入時記下 Supabase 的 sub（範例 10.2）。</summary>
    public void LinkAuthUser(Guid authUserId) => AuthUserId = authUserId;
}
