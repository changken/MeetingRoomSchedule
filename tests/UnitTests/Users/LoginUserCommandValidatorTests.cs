using FluentValidation.TestHelper;
using MeetingRoomSchedule.Api.Features.Users;

namespace MeetingRoomSchedule.UnitTests.Users;

public sealed class LoginUserCommandValidatorTests
{
    private readonly Login.Validator _validator = new();

    [Fact]
    public void Validator_Should_HaveError_WhenEmailIsEmpty()
    {
        var command = new Login.Command(string.Empty, "Password123");

        TestValidationResult<Login.Command> result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(c => c.Email);
    }

    [Fact]
    public void Validator_Should_HaveError_WhenEmailIsInvalid()
    {
        var command = new Login.Command("not-an-email", "Password123");

        TestValidationResult<Login.Command> result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(c => c.Email);
    }

    [Fact]
    public void Validator_Should_HaveError_WhenPasswordIsEmpty()
    {
        var command = new Login.Command("test@example.com", string.Empty);

        TestValidationResult<Login.Command> result = _validator.TestValidate(command);

        result.ShouldHaveValidationErrorFor(c => c.Password);
    }

    [Fact]
    public void Validator_Should_NotHaveErrors_WhenCommandIsValid()
    {
        var command = new Login.Command("test@example.com", "Password123");

        TestValidationResult<Login.Command> result = _validator.TestValidate(command);

        result.ShouldNotHaveAnyValidationErrors();
    }
}
