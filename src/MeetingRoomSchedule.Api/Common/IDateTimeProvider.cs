namespace MeetingRoomSchedule.Api.Common;

public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
}
