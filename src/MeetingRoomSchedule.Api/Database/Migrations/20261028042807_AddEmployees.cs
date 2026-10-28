using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class AddEmployees : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "meeting");

        migrationBuilder.CreateTable(
            name: "employees",
            schema: "meeting",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                email = table.Column<string>(type: "text", nullable: false),
                display_name = table.Column<string>(type: "text", nullable: false),
                role = table.Column<string>(type: "text", nullable: false),
                auth_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_employees", x => x.id);
                table.CheckConstraint("ck_employees_role", "role IN ('employee', 'admin')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_employees_auth_user_id",
            schema: "meeting",
            table: "employees",
            column: "auth_user_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_employees_email",
            schema: "meeting",
            table: "employees",
            column: "email",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "employees",
            schema: "meeting");
    }
}
