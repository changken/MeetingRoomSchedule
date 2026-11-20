using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests.Bookings;

public sealed class BookingRulesTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 員工取得規則參數_包含時間格_時段長度_期限_開放時間_開放星期與報到時窗()
    {
        var sub = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@example.com";
        await _factory.CreateEmployeeAsync(email, "Rules", EmployeeRole.Employee, sub);
        Authenticate(TestJwt.Create(sub, email));

        HttpResponseMessage response = await HttpClient.GetAsync("/booking-rules");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        JsonElement rules = await response.Content.ReadFromJsonAsync<JsonElement>();
        rules.GetProperty("slotMinutes").GetInt32().ShouldBe(15);
        rules.GetProperty("minDurationMinutes").GetInt32().ShouldBe(15);
        rules.GetProperty("maxDurationMinutes").GetInt32().ShouldBe(240);
        rules.GetProperty("bookingHorizonDays").GetInt32().ShouldBe(30);
        rules.GetProperty("openingTime").GetString().ShouldBe("08:00");
        rules.GetProperty("closingTime").GetString().ShouldBe("20:00");
        rules.GetProperty("timeZone").GetString().ShouldBe("Asia/Taipei");
        // 0 = 星期日、1 = 星期一，與 JavaScript 的 getDay() 相同；週末不開放
        rules.GetProperty("openDays").EnumerateArray().Select(d => d.GetInt32()).ShouldBe([1, 2, 3, 4, 5]);
        rules.GetProperty("checkInOpensBeforeMinutes").GetInt32().ShouldBe(10);
        rules.GetProperty("checkInDeadlineMinutes").GetInt32().ShouldBe(15);
    }

    [Fact]
    public async Task 沒帶token時回401()
    {
        (await HttpClient.GetAsync("/booking-rules")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }
}
