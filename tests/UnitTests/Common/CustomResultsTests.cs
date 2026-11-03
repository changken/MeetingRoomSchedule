using MeetingRoomSchedule.Api.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Web.Api.UnitTests.Common;

public class CustomResultsTests
{
    [Fact]
    public void Forbidden錯誤轉成403的ProblemDetails()
    {
        var error = Error.Forbidden("Auth.NotEmployee", "不是員工");

        var result = (ProblemHttpResult)CustomResults.Problem(Result.Failure(error));

        result.StatusCode.ShouldBe(403);
        result.ProblemDetails.Title.ShouldBe("Auth.NotEmployee");
        result.ProblemDetails.Detail.ShouldBe("不是員工");
        result.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc7231#section-6.5.3");
    }

    [Fact]
    public void Unprocessable錯誤轉成422的ProblemDetails()
    {
        var error = Error.Unprocessable("Booking.OverCapacity", "超過容量");

        var result = (ProblemHttpResult)CustomResults.Problem(Result.Failure(error));

        result.StatusCode.ShouldBe(422);
        result.ProblemDetails.Title.ShouldBe("Booking.OverCapacity");
        result.ProblemDetails.Detail.ShouldBe("超過容量");
        result.ProblemDetails.Type.ShouldBe("https://tools.ietf.org/html/rfc4918#section-11.2");
    }
}
