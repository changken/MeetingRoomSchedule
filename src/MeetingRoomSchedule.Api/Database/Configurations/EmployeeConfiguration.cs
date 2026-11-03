using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Database.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("employees", t =>
            t.HasCheckConstraint("ck_employees_role", "role IN ('employee', 'admin')"));

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Email).IsRequired();
        // email 的唯一性在 migration 用 lower(email) 的 unique index 保證（EF 表達不了）

        builder.Property(e => e.DisplayName).IsRequired();

        // 角色以小寫文字存放：employee | admin
        builder.Property(e => e.Role)
            .HasConversion(
                role => role == EmployeeRole.Admin ? "admin" : "employee",
                text => text == "admin" ? EmployeeRole.Admin : EmployeeRole.Employee)
            .IsRequired();

        // 第一次登入才寫入，所以可為 null；unique 允許多個 null
        builder.HasIndex(e => e.AuthUserId).IsUnique();
    }
}
