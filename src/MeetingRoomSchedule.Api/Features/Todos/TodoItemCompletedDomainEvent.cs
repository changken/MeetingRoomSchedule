using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Todos;

public sealed record TodoItemCompletedDomainEvent(Guid TodoItemId) : IDomainEvent;
