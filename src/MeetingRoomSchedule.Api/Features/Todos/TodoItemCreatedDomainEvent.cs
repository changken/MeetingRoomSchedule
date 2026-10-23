using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Todos;

public sealed record TodoItemCreatedDomainEvent(Guid TodoItemId) : IDomainEvent;
