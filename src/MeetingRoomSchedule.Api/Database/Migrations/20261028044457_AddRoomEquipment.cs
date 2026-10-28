using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class AddRoomEquipment : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "room_equipment",
            schema: "meeting",
            columns: table => new
            {
                room_id = table.Column<Guid>(type: "uuid", nullable: false),
                equipment_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_room_equipment", x => new { x.room_id, x.equipment_id });
                table.ForeignKey(
                    name: "fk_room_equipment_equipment_equipment_id",
                    column: x => x.equipment_id,
                    principalSchema: "meeting",
                    principalTable: "equipment",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_room_equipment_rooms_room_id",
                    column: x => x.room_id,
                    principalSchema: "meeting",
                    principalTable: "rooms",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_room_equipment_equipment_id",
            schema: "meeting",
            table: "room_equipment",
            column: "equipment_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "room_equipment",
            schema: "meeting");
    }
}
