using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Todos;

public sealed record TodoItemUpdatedDomainEvent(Guid TodoItemId) : IDomainEvent;
