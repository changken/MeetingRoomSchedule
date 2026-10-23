using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Database;

public interface IDomainEventsDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default);
}
