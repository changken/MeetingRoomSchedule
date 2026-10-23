using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Common;

internal sealed class DateTimeProvider : IDateTimeProvider
{
    public DateTime UtcNow => DateTime.UtcNow;
}
