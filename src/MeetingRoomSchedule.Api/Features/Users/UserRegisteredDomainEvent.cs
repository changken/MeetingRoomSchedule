using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Features.Users;

public sealed record UserRegisteredDomainEvent(Guid UserId, string Email) : IDomainEvent;
