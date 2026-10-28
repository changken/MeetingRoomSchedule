using FluentValidation.Results;
using MeetingRoomSchedule.Api.Features.Rooms;

namespace Web.Api.UnitTests.Rooms;

public sealed class UpdateRoomValidatorTests
{
    private readonly UpdateRoom.Validator _validator = new();

    [Fact]
    public void 有名稱且Capacity為正整數_通過驗證()
    {
        ValidationResult result = _validator.Validate(new UpdateRoom.Command(Guid.NewGuid(), "大會議室", 8));

        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 名稱空白_驗證失敗(string name)
    {
        ValidationResult result = _validator.Validate(new UpdateRoom.Command(Guid.NewGuid(), name, 8));

        result.IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Capacity不是正整數_驗證失敗(int capacity)
    {
        ValidationResult result = _validator.Validate(new UpdateRoom.Command(Guid.NewGuid(), "大會議室", capacity));

        result.IsValid.ShouldBeFalse();
    }
}
