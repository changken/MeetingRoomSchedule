using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class RemoveRedundantBookingOrganizerIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 複合 index ix_bookings_organizer_id_period_start 已涵蓋 organizer_id 前綴，單欄位 index 是重複的
        migrationBuilder.DropIndex(
            name: "ix_bookings_organizer_id",
            schema: "meeting",
            table: "bookings");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_bookings_organizer_id",
            schema: "meeting",
            table: "bookings",
            column: "organizer_id");
    }
}
