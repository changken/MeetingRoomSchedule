namespace MeetingRoomSchedule.Api.Common;

internal static class RequestLogContext
{
    internal const string EmployeeIdProperty = "EmployeeId";
    internal const string EmployeeDisplayNameProperty = "EmployeeDisplayName";
    internal const string AccountIdProperty = "AccountId";

    private static readonly object EmployeeKey = new();
    private static readonly object AccountIdKey = new();

    private sealed record EmployeeInfo(Guid Id, string DisplayName);

    internal static void SetEmployee(HttpContext httpContext, Guid employeeId, string displayName) =>
        httpContext.Items[EmployeeKey] = new EmployeeInfo(employeeId, displayName);

    internal static bool TryGetEmployee(HttpContext httpContext, out Guid employeeId, out string displayName)
    {
        if (httpContext.Items.TryGetValue(EmployeeKey, out object? value) && value is EmployeeInfo info)
        {
            employeeId = info.Id;
            displayName = info.DisplayName;
            return true;
        }

        employeeId = Guid.Empty;
        displayName = string.Empty;
        return false;
    }

    internal static void SetAccountId(HttpContext httpContext, Guid accountId) =>
        httpContext.Items[AccountIdKey] = accountId;

    internal static bool TryGetAccountId(HttpContext httpContext, out Guid accountId)
    {
        if (httpContext.Items.TryGetValue(AccountIdKey, out object? value) && value is Guid id)
        {
            accountId = id;
            return true;
        }

        accountId = Guid.Empty;
        return false;
    }
}
