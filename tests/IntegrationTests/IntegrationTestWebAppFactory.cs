using IntegrationTests.Clock;
using IntegrationTests.Observability;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Serilog.Core;
using Testcontainers.PostgreSql;
using MeetingRoomSchedule.Api;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Employees;

namespace IntegrationTests;

public sealed class IntegrationTestWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _dbContainer = new PostgreSqlBuilder("postgres:17")
        .WithDatabase("clean-architecture")
        .WithUsername("postgres")
        .WithPassword("postgres")
        .Build();

    // 假時鐘：取代應用程式的 IDateTimeProvider，測試可設定任意 UTC 時間
    public FakeDateTimeProvider Clock { get; } = new();

    // 記憶體 Serilog sink：測試用來檢查結構化 log 內容與屬性
    public InMemoryLogSink LogSink { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDateTimeProvider>();
            services.AddSingleton<IDateTimeProvider>(Clock);
            services.AddSingleton<ILogEventSink>(LogSink);
        });

        builder.UseSetting("ConnectionStrings:Database", _dbContainer.GetConnectionString());

        // 不連 Supabase：Supabase:Url 隨便給一個，OIDC discovery 改由下面的靜態設定取代
        builder.UseSetting("Supabase:Url", "https://localhost");

        // 覆寫 JwtBearer 的驗證設定，改用測試自己產生的非對稱金鑰
        builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = TestJwt.Issuer };
                configuration.SigningKeys.Add(TestJwt.ValidationKey);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            }));

        // 停用背景釋放排程，避免干擾測試裡手動控制的時鐘與資料
        builder.UseSetting("NoShowRelease:Enabled", "false");

        // 不在啟動時套用 Demo seed，避免污染共用的測試資料
        builder.UseSetting("DemoSeed:ApplyOnStartup", "false");
        // 固定網域，避免被本機 user-secrets 的 DemoSeed:EmailDomain 影響測試
        builder.UseSetting("DemoSeed:EmailDomain", "demo.example.com");

        // Relax rate limiting so the test suite is not throttled.
        builder.UseSetting("RateLimiting:Global:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Authentication:PermitLimit", "100000");
    }

    /// <summary>直接在 DB 建立 Employee（測試資料）。</summary>
    public async Task<Employee> CreateEmployeeAsync(
        string email,
        string displayName,
        EmployeeRole role = EmployeeRole.Employee,
        Guid? authUserId = null)
    {
        using IServiceScope scope = Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var employee = new Employee(Guid.NewGuid(), email, displayName, role, authUserId, DateTime.UtcNow);
        dbContext.Employees.Add(employee);
        await dbContext.SaveChangesAsync();

        return employee;
    }

    /// <summary>從 DB 讀回 Employee，用來驗證寫入結果。</summary>
    public async Task<Employee> GetEmployeeAsync(Guid id)
    {
        using IServiceScope scope = Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await dbContext.Employees.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    public async Task InitializeAsync()
    {
        await _dbContainer.StartAsync();

        using IServiceScope scope = Services.CreateScope();
        ApplicationDbContext dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await dbContext.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await _dbContainer.DisposeAsync();
        await base.DisposeAsync();
    }
}
