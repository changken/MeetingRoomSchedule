using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class EmployeeEmailCaseInsensitiveUnique : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_employees_email",
            schema: "meeting",
            table: "employees");

        // 不變條件：email 不分大小寫唯一（EF 表達不了 lower(email) 索引，ADR 0002）
        migrationBuilder.Sql(
            "CREATE UNIQUE INDEX ix_employees_email_lower ON meeting.employees (lower(email));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX meeting.ix_employees_email_lower;");

        migrationBuilder.CreateIndex(
            name: "ix_employees_email",
            schema: "meeting",
            table: "employees",
            column: "email",
            unique: true);
    }
}
