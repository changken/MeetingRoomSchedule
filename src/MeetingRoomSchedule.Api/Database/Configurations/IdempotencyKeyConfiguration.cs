using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.Employees;

namespace MeetingRoomSchedule.Api.Database.Configurations;

internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.ToTable("idempotency_keys");

        // 冪等只跟自己的請求比對：主鍵是 (organizer_id, idempotency_key)（ADR 0005）
        builder.HasKey(k => new { k.OrganizerId, k.Key });
        builder.Property(k => k.Key).HasColumnName("idempotency_key");
        builder.Property(k => k.RequestHash).IsRequired();

        builder.HasOne<Employee>().WithMany().HasForeignKey(k => k.OrganizerId).OnDelete(DeleteBehavior.Restrict);
        // Booking 不提供刪除；cascade 只讓清空 bookings 的測試不被冪等紀錄擋住
        builder.HasOne<Booking>().WithMany().HasForeignKey(k => k.BookingId).OnDelete(DeleteBehavior.Cascade);
    }
}
