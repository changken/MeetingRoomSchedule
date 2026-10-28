using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using MeetingRoomSchedule.Api.Features.Bookings;

namespace MeetingRoomSchedule.Api.Database;

/// <summary>
/// 複合 index ix_bookings_organizer_id_period_start（raw SQL，見 migration）已涵蓋 organizer_id 前綴，
/// 所以 Booking.OrganizerId 不讓 EF 另外自動產生單欄位 FK index，避免重複；其他 FK 照舊。
/// </summary>
internal sealed class SkipBookingOrganizerIndexConvention(ProviderConventionSetBuilderDependencies dependencies)
    : ForeignKeyIndexConvention(dependencies)
{
    protected override IConventionIndex? CreateIndex(
        IReadOnlyList<IConventionProperty> properties, bool unique, IConventionEntityTypeBuilder entityTypeBuilder)
    {
        if (entityTypeBuilder.Metadata.ClrType == typeof(Booking)
            && properties is [{ Name: nameof(Booking.OrganizerId) }])
        {
            return null;
        }

        return base.CreateIndex(properties, unique, entityTypeBuilder);
    }
}
