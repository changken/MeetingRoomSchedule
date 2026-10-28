using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Features.Employees;

namespace Web.Api.UnitTests;

public sealed class PermissionProviderTests
{
    private sealed class FakeCurrentEmployee(EmployeeRole role) : ICurrentEmployee
    {
        public Task<CurrentEmployee?> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult<CurrentEmployee?>(new CurrentEmployee(Guid.NewGuid(), "a@example.com", "A", role));
    }

    [Fact]
    public async Task Admin角色取得rooms冒號manage權限()
    {
        var provider = new PermissionProvider(new FakeCurrentEmployee(EmployeeRole.Admin));

        HashSet<string> permissions = await provider.GetForCurrentEmployeeAsync(CancellationToken.None);

        permissions.ShouldContain("rooms:manage");
    }

    [Fact]
    public async Task Employee角色沒有任何權限()
    {
        var provider = new PermissionProvider(new FakeCurrentEmployee(EmployeeRole.Employee));

        HashSet<string> permissions = await provider.GetForCurrentEmployeeAsync(CancellationToken.None);

        permissions.ShouldBeEmpty();
    }
}
