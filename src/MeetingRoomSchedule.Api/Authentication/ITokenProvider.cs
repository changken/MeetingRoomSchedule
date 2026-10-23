using MeetingRoomSchedule.Api.Features.Users;

namespace MeetingRoomSchedule.Api.Authentication;

public interface ITokenProvider
{
    string Create(User user);

    string GenerateRefreshToken();
}
