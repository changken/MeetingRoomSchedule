using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MeetingRoomSchedule.Api.Features.Equipment;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace MeetingRoomSchedule.Api.Database.Configurations;

internal sealed class RoomEquipmentConfiguration : IEntityTypeConfiguration<RoomEquipment>
{
    public void Configure(EntityTypeBuilder<RoomEquipment> builder)
    {
        builder.ToTable("room_equipment");

        builder.HasKey(re => new { re.RoomId, re.EquipmentId });

        // Room 不提供刪除，這裡的 cascade 只讓測試能清空 rooms
        builder.HasOne<Room>().WithMany().HasForeignKey(re => re.RoomId).OnDelete(DeleteBehavior.Cascade);

        // 還有 Room 在用的 Equipment 不能刪：不加 cascade，撞 FK 時 DeleteEquipment 回 409（ERD、範例 9.5）
        builder.HasOne<Equipment>().WithMany().HasForeignKey(re => re.EquipmentId).OnDelete(DeleteBehavior.Restrict);
    }
}
