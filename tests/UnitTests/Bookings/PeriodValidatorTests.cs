using FluentValidation.Results;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Features.Bookings;

namespace Web.Api.UnitTests.Bookings;

// 對應 docs/domain/examples.md 範例 1.2–1.6；「現在」預設為 2026-11-02（一）09:00 Asia/Taipei
public sealed class PeriodValidatorTests
{
    private static readonly TimeSpan Taipei = TimeSpan.FromHours(8);

    private sealed record Candidate(DateTimeOffset Start, DateTimeOffset End);

    private static DateTimeOffset T(int month, int day, int hour, int minute) =>
        new(2026, month, day, hour, minute, 0, Taipei);

    private static ValidationResult Validate(DateTimeOffset start, DateTimeOffset end, DateTimeOffset? now = null)
    {
        IDateTimeProvider clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns((now ?? T(11, 2, 9, 0)).UtcDateTime);

        var validator = new PeriodValidator<Candidate>(clock, c => c.Start, c => c.End);
        return validator.Validate(new Candidate(start, end));
    }

    private static void ShouldFailWith(ValidationResult result, string message) =>
        result.Errors.ShouldContain(e => e.ErrorMessage.Contains(message));

    [Fact]
    public void 範例1_1_合法時段通過()
    {
        Validate(T(11, 3, 10, 0), T(11, 3, 11, 0)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_2_開始時間沒對齊Slot_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 10, 10), T(11, 3, 11, 0)), "開始和結束時間必須對齊 15 分鐘");
    }

    [Fact]
    public void 範例1_2_結束時間沒對齊Slot_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 10, 0), T(11, 3, 11, 5)), "開始和結束時間必須對齊 15 分鐘");
    }

    [Fact]
    public void 範例1_2_有秒數_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 10, 0).AddSeconds(30), T(11, 3, 11, 0)), "開始和結束時間必須對齊 15 分鐘");
    }

    [Fact]
    public void 範例1_2_用UTC位移表示的對齊時段_通過()
    {
        Validate(T(11, 3, 10, 0).ToOffset(TimeSpan.Zero), T(11, 3, 11, 0).ToOffset(TimeSpan.Zero))
            .IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_3_剛好4小時_通過()
    {
        Validate(T(11, 3, 10, 0), T(11, 3, 14, 0)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_3_4小時15分_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 10, 0), T(11, 3, 14, 15)), "最長 4 小時");
    }

    [Fact]
    public void 剛好15分鐘_通過()
    {
        Validate(T(11, 3, 10, 0), T(11, 3, 10, 15)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public void 長度為0或結束早於開始_拒絕(int minutes)
    {
        ShouldFailWith(Validate(T(11, 3, 10, 0), T(11, 3, 10, 0).AddMinutes(minutes)), "最短 15 分鐘");
    }

    [Fact]
    public void 範例1_4_開始時間早於現在_拒絕()
    {
        ShouldFailWith(
            Validate(T(11, 2, 9, 0), T(11, 2, 10, 0), now: T(11, 2, 9, 7)),
            "開始時間必須晚於現在");
    }

    [Fact]
    public void 範例1_4_開始時間等於現在_拒絕()
    {
        ShouldFailWith(
            Validate(T(11, 2, 9, 0), T(11, 2, 10, 0), now: T(11, 2, 9, 0)),
            "開始時間必須晚於現在");
    }

    [Fact]
    public void 範例1_4_下一個Slot_通過()
    {
        Validate(T(11, 2, 9, 15), T(11, 2, 10, 0), now: T(11, 2, 9, 7)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_5_比現在加30天早15分鐘_通過()
    {
        Validate(T(12, 2, 8, 45), T(12, 2, 9, 30)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_5_剛好等於現在加30天_拒絕()
    {
        ShouldFailWith(Validate(T(12, 2, 9, 0), T(12, 2, 9, 30)), "只能預約 30 天內");
    }

    [Fact]
    public void 範例1_6_20點結束_通過()
    {
        Validate(T(11, 3, 19, 0), T(11, 3, 20, 0)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_6_8點開始_通過()
    {
        Validate(T(11, 3, 8, 0), T(11, 3, 9, 0)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 範例1_6_超過20點結束_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 19, 30), T(11, 3, 20, 15)), "超出開放時間 08:00–20:00");
    }

    [Fact]
    public void 早於8點開始_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 7, 45), T(11, 3, 8, 30)), "超出開放時間 08:00–20:00");
    }

    [Fact]
    public void 跨日_拒絕()
    {
        ShouldFailWith(Validate(T(11, 3, 19, 0), T(11, 4, 1, 0)), "超出開放時間 08:00–20:00");
    }

    [Theory]
    [InlineData(7)] // 週六
    [InlineData(8)] // 週日
    public void 範例1_6_週末_拒絕(int day)
    {
        ShouldFailWith(Validate(T(11, day, 10, 0), T(11, day, 11, 0)), "週末不開放");
    }

    [Fact]
    public void 開放時間以Taipei判斷而非請求的位移()
    {
        // 11-03 02:00Z 是 Taipei 10:00，位移為 UTC 仍屬開放時間
        var start = new DateTimeOffset(2026, 11, 3, 2, 0, 0, TimeSpan.Zero);

        Validate(start, start.AddHours(1)).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void 用負位移表示的週五晚間時段_以Taipei判斷為週六_拒絕()
    {
        // 11-06(五) 19:00 -05:00 = 11-07(六) 08:00 Taipei
        var start = new DateTimeOffset(2026, 11, 6, 19, 0, 0, TimeSpan.FromHours(-5));

        ShouldFailWith(Validate(start, start.AddHours(1)), "週末不開放");
    }
}
