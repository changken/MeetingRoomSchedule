using MeetingRoomSchedule.Api.Features.Rooms;

namespace Web.Api.UnitTests.Rooms;

public sealed class SetRoomEquipmentValidatorTests
{
    private readonly SetRoomEquipment.Validator _validator = new();

    [Fact]
    public void codes為空陣列_通過驗證()
    {
        _validator.Validate(new SetRoomEquipment.Command(Guid.NewGuid(), [])).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void codes為null_驗證失敗()
    {
        _validator.Validate(new SetRoomEquipment.Command(Guid.NewGuid(), null!)).IsValid.ShouldBeFalse();
    }
}
