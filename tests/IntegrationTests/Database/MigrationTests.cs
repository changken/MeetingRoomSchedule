using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MeetingRoomSchedule.Api.Database;

namespace IntegrationTests.Database;

public sealed class MigrationTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private readonly IntegrationTestWebAppFactory _factory = factory;

    [Fact]
    public async Task 套用初始migration後_meeting_schema底下有migration_history表()
    {
        List<string> tables = await QueryTableNamesAsync("meeting");

        tables.ShouldContain("__EFMigrationsHistory");
    }

    [Fact]
    public async Task 套用初始migration後_public底下沒有我們的表()
    {
        List<string> tables = await QueryTableNamesAsync("public");

        tables.ShouldBeEmpty();
    }

    private async Task<List<string>> QueryTableNamesAsync(string schema)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await dbContext.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = {schema}")
            .ToListAsync();
    }
}
