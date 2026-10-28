using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Database.Configurations;

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        // 只能是四種狀態、人數必須為正（ERD）；
        // exclusion constraint、range CHECK、狀態與時間戳一致 CHECK、partial index 見 migration 的 raw SQL（ADR 0002）
        builder.ToTable("bookings", t =>
        {
            t.HasCheckConstraint("ck_bookings_status", "status IN ('confirmed', 'checked_in', 'cancelled', 'released')");
            t.HasCheckConstraint("ck_bookings_expected_attendees", "expected_attendees > 0");
        });

        builder.HasKey(b => b.Id);

        builder.Property(b => b.Subject).IsRequired();
        builder.Property(b => b.Period).HasColumnType("tstzrange");

        builder.Property(b => b.Status)
            .HasConversion(
                status => ToText(status),
                text => FromText(text))
            .IsRequired();

        // Room 不提供刪除，有 Booking 紀錄的 Room 本來就刪不掉（ERD），所以不 cascade
        builder.HasOne<Room>().WithMany().HasForeignKey(b => b.RoomId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(b => b.OrganizerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Employee>().WithMany().HasForeignKey(b => b.CancelledBy).OnDelete(DeleteBehavior.Restrict);
    }

    private static string ToText(BookingStatus status) => status switch
    {
        BookingStatus.CheckedIn => "checked_in",
        BookingStatus.Cancelled => "cancelled",
        BookingStatus.Released => "released",
        _ => "confirmed"
    };

    private static BookingStatus FromText(string text) => text switch
    {
        "checked_in" => BookingStatus.CheckedIn,
        "cancelled" => BookingStatus.Cancelled,
        "released" => BookingStatus.Released,
        _ => BookingStatus.Confirmed
    };
}
