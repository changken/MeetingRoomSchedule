using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Database.Configurations;

internal sealed class RoomConfiguration : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> builder)
    {
        // Capacity 必須為正整數（ERD：capacity CHECK > 0）
        builder.ToTable("rooms", t =>
            t.HasCheckConstraint("ck_rooms_capacity", "capacity > 0"));

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Name).IsRequired();
        builder.HasIndex(r => r.Name).IsUnique();

        builder.Property(r => r.IsActive).HasDefaultValue(true);
    }
}
