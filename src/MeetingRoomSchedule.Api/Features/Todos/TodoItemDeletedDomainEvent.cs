using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Todos;

public sealed record TodoItemDeletedDomainEvent(Guid TodoItemId) : IDomainEvent;
