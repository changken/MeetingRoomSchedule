using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class AddRooms : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // rooms 的 name 唯一（ix_rooms_name）、capacity 必須為正整數（ck_rooms_capacity）；
        // 兩者 EF 都能表達，不需要 raw SQL
        migrationBuilder.CreateTable(
            name: "rooms",
            schema: "meeting",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                capacity = table.Column<int>(type: "integer", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_rooms", x => x.id);
                table.CheckConstraint("ck_rooms_capacity", "capacity > 0");
            });

        migrationBuilder.CreateIndex(
            name: "ix_rooms_name",
            schema: "meeting",
            table: "rooms",
            column: "name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "rooms",
            schema: "meeting");
    }
}
