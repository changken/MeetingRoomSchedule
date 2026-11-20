using MeetingRoomSchedule.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace IntegrationTests.Database;

/// <summary>
/// 啟動時要不要自動 migration，由 Database:ApplyMigrationsOnStartup 決定；
/// 沒設時 Development／Testing 會 migrate，Production 不會。
/// 每個案例用自己的空資料庫，才看得出「有沒有 migrate」。
/// </summary>
public sealed class ApplyMigrationsOnStartupTests(ApplyMigrationsOnStartupTests.PostgresFixture postgres)
    : IClassFixture<ApplyMigrationsOnStartupTests.PostgresFixture>
{
    [Fact]
    public async Task Production環境_旗標為true時_啟動會套用migration()
    {
        string database = await postgres.CreateEmptyDatabaseAsync();

        await StartAppAsync("Production", database, applyMigrationsOnStartup: "true");

        (await postgres.MeetingSchemaExistsAsync(database)).ShouldBeTrue();
    }

    [Fact]
    public async Task Production環境_旗標為false時_啟動不會套用migration()
    {
        string database = await postgres.CreateEmptyDatabaseAsync();

        await StartAppAsync("Production", database, applyMigrationsOnStartup: "false");

        (await postgres.MeetingSchemaExistsAsync(database)).ShouldBeFalse();
    }

    [Fact]
    public async Task Testing環境_明確關閉旗標時_啟動不會套用migration()
    {
        string database = await postgres.CreateEmptyDatabaseAsync();

        await StartAppAsync("Testing", database, applyMigrationsOnStartup: "false");

        (await postgres.MeetingSchemaExistsAsync(database)).ShouldBeFalse();
    }

    /// <summary>啟動整個應用程式（Program 的啟動流程會在 host 建好時執行），再關掉。</summary>
    private async Task StartAppAsync(string environment, string database, string applyMigrationsOnStartup)
    {
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using WebApplicationFactory<Program> factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:Database", postgres.ConnectionStringFor(database));
            builder.UseSetting("Database:ApplyMigrationsOnStartup", applyMigrationsOnStartup);

            // 不連 Supabase、不跑背景釋放、不套 demo seed，只觀察 migration
            builder.UseSetting("Supabase:Url", "https://localhost");
            builder.UseSetting("NoShowRelease:Enabled", "false");
            builder.UseSetting("DemoSeed:ApplyOnStartup", "false");
        });

        // 取 Services 才會真的把 host 建起來
        _ = factory.Services;
    }

    public sealed class PostgresFixture : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

        private int _databaseCount;

        public Task InitializeAsync() => _container.StartAsync();

        public Task DisposeAsync() => _container.DisposeAsync().AsTask();

        public string ConnectionStringFor(string database) =>
            new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database }.ConnectionString;

        public async Task<string> CreateEmptyDatabaseAsync()
        {
            string database = $"migrate_{Interlocked.Increment(ref _databaseCount)}";

            await using var connection = new NpgsqlConnection(_container.GetConnectionString());
            await connection.OpenAsync();
            // 資料庫名稱是上面自己用計數器產生的，不是外部輸入；CREATE DATABASE 不能用參數
#pragma warning disable CA2100
            await using var command = new NpgsqlCommand($"CREATE DATABASE {database}", connection);
#pragma warning restore CA2100
            await command.ExecuteNonQueryAsync();

            return database;
        }

        public async Task<bool> MeetingSchemaExistsAsync(string database)
        {
            await using var connection = new NpgsqlConnection(ConnectionStringFor(database));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = 'meeting')",
                connection);

            return (bool)(await command.ExecuteScalarAsync())!;
        }
    }
}
