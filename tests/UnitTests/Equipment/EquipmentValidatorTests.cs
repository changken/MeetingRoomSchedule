using MeetingRoomSchedule.Api.Features.Equipment;

namespace Web.Api.UnitTests.Equipment;

public sealed class EquipmentValidatorTests
{
    [Theory]
    [InlineData("projector", "投影機", true)]
    [InlineData("", "投影機", false)]
    [InlineData("  ", "投影機", false)]
    [InlineData("projector", "", false)]
    [InlineData("projector", " ", false)]
    public void 新增Equipment的代碼或名稱空白時驗證失敗(string code, string name, bool expected)
    {
        var validator = new CreateEquipment.Validator();

        validator.Validate(new CreateEquipment.Command(code, name)).IsValid.ShouldBe(expected);
    }

    [Theory]
    [InlineData("白板", true)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    public void 修改Equipment的名稱空白時驗證失敗(string name, bool expected)
    {
        var validator = new UpdateEquipment.Validator();

        validator.Validate(new UpdateEquipment.Command(Guid.NewGuid(), name)).IsValid.ShouldBe(expected);
    }
}
