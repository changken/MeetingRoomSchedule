using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 資料表放在 meeting schema，不放 public（Supabase 的 Data API 會暴露 public）
        migrationBuilder.EnsureSchema(name: "meeting");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropSchema(name: "meeting");
    }
}
