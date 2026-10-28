using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace MeetingRoomSchedule.Database.Migrations;

/// <inheritdoc />
public partial class AddBookings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 不變條件：同一 Room 的 Active Booking 不重疊 —— exclusion constraint 要比較 uuid =，需要 btree_gist（ADR 0001、0002）
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

        migrationBuilder.CreateTable(
            name: "bookings",
            schema: "meeting",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                room_id = table.Column<Guid>(type: "uuid", nullable: false),
                organizer_id = table.Column<Guid>(type: "uuid", nullable: false),
                subject = table.Column<string>(type: "text", nullable: false),
                expected_attendees = table.Column<int>(type: "integer", nullable: false),
                period = table.Column<NpgsqlRange<DateTime>>(type: "tstzrange", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                checked_in_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                cancelled_by = table.Column<Guid>(type: "uuid", nullable: true),
                cancel_reason = table.Column<string>(type: "text", nullable: true),
                released_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bookings", x => x.id);
                table.CheckConstraint("ck_bookings_expected_attendees", "expected_attendees > 0");
                table.CheckConstraint("ck_bookings_status", "status IN ('confirmed', 'checked_in', 'cancelled', 'released')");
                table.ForeignKey(
                    name: "fk_bookings_employees_cancelled_by",
                    column: x => x.cancelled_by,
                    principalSchema: "meeting",
                    principalTable: "employees",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_bookings_employees_organizer_id",
                    column: x => x.organizer_id,
                    principalSchema: "meeting",
                    principalTable: "employees",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_bookings_rooms_room_id",
                    column: x => x.room_id,
                    principalSchema: "meeting",
                    principalTable: "rooms",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "idempotency_keys",
            schema: "meeting",
            columns: table => new
            {
                organizer_id = table.Column<Guid>(type: "uuid", nullable: false),
                idempotency_key = table.Column<string>(type: "text", nullable: false),
                request_hash = table.Column<string>(type: "text", nullable: false),
                booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_idempotency_keys", x => new { x.organizer_id, x.idempotency_key });
                table.ForeignKey(
                    name: "fk_idempotency_keys_bookings_booking_id",
                    column: x => x.booking_id,
                    principalSchema: "meeting",
                    principalTable: "bookings",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_idempotency_keys_employees_organizer_id",
                    column: x => x.organizer_id,
                    principalSchema: "meeting",
                    principalTable: "employees",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_bookings_cancelled_by",
            schema: "meeting",
            table: "bookings",
            column: "cancelled_by");

        migrationBuilder.CreateIndex(
            name: "ix_bookings_organizer_id",
            schema: "meeting",
            table: "bookings",
            column: "organizer_id");

        migrationBuilder.CreateIndex(
            name: "ix_bookings_room_id",
            schema: "meeting",
            table: "bookings",
            column: "room_id");

        migrationBuilder.CreateIndex(
            name: "ix_idempotency_keys_booking_id",
            schema: "meeting",
            table: "idempotency_keys",
            column: "booking_id");

        // 不變條件：同一間 Room 的 Active Booking（confirmed、checked_in）Period 不能重疊，
        // 這只靠 DB 保證；已取消、已釋放的不佔位。撞到時是 SQLSTATE 23P01（ADR 0001）
        migrationBuilder.Sql("""
            ALTER TABLE meeting.bookings
                ADD CONSTRAINT ex_bookings_room_period_active
                EXCLUDE USING gist (room_id WITH =, period WITH &&)
                WHERE (status IN ('confirmed', 'checked_in'));
            """);

        // 不變條件：Period 一律是半開區間 [start, end)，且不能是空區間（EF 表達不了 range 函式，ADR 0002）
        migrationBuilder.Sql("""
            ALTER TABLE meeting.bookings
                ADD CONSTRAINT ck_bookings_period_half_open
                CHECK (lower_inc(period) AND NOT upper_inc(period) AND NOT isempty(period));
            """);

        // 不變條件：狀態和時間戳要一致，避免出現半套的狀態轉換
        // （checked_in 一定有 checked_in_at；cancelled 一定有 cancelled_at 和 cancelled_by；released 一定有 released_at）
        migrationBuilder.Sql("""
            ALTER TABLE meeting.bookings
                ADD CONSTRAINT ck_bookings_status_timestamps
                CHECK (
                    (status <> 'checked_in' OR checked_in_at IS NOT NULL)
                    AND (status <> 'cancelled' OR (cancelled_at IS NOT NULL AND cancelled_by IS NOT NULL))
                    AND (status <> 'released' OR released_at IS NOT NULL)
                );
            """);

        // 不變條件：未報到釋放只找 confirmed 且已逾時的 Booking（ADR 0003）；
        // partial index 讓背景排程與寫入前釋放不必掃整張表
        migrationBuilder.Sql("""
            CREATE INDEX ix_bookings_period_confirmed
                ON meeting.bookings (lower(period))
                WHERE status = 'confirmed';
            """);

        // 查詢支援：「我的預約」依 Organizer 與開始時間排序
        migrationBuilder.Sql("""
            CREATE INDEX ix_bookings_organizer_id_period_start
                ON meeting.bookings (organizer_id, lower(period));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "idempotency_keys",
            schema: "meeting");

        migrationBuilder.DropTable(
            name: "bookings",
            schema: "meeting");
    }
}
