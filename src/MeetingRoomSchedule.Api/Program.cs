using System.Reflection;
using FluentValidation;
using HealthChecks.UI.Client;
using MeetingRoomSchedule.Api;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Features.DemoOperations;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// 啟用 Serilog：若設定檔有 Serilog 區段（Development）則沿用，否則（Production／Testing）輸出單行 JSON 到 console
builder.Host.UseSerilog(
    (context, services, loggerConfig) =>
    {
        loggerConfig.Enrich.FromLogContext();

        if (context.Configuration.GetSection("Serilog").Exists())
        {
            loggerConfig.ReadFrom.Configuration(context.Configuration);
        }
        else
        {
            loggerConfig
                .MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
                .WriteTo.Console(new RenderedCompactJsonFormatter());
        }

        foreach (ILogEventSink sink in services.GetServices<ILogEventSink>())
        {
            loggerConfig.WriteTo.Sink(sink);
        }
    },
    preserveStaticLogger: true);

builder.Services.AddOpenApiWithAuth();

builder.Services
    .AddApplication()
    .AddPresentation()
    .AddInfrastructure(builder.Configuration);

builder.Services.AddObservability(builder.Configuration, builder.Environment.ApplicationName);

builder.Services.AddRateLimitingInternal(builder.Configuration);

// 部署在反向代理後面（Azure Container Apps 的 Ingress，或 k3s 前面的 cloudflared）：連線 IP 是代理的內網位址，要從 X-Forwarded-For 還原訪客 IP，rate limit 才不會全部共用一個額度。
// 容器不直接對外開放埠、只有代理連得到，所以信任任何來源的轉發標頭；ForwardLimit=1 只取最近一層代理寫入的值。
// 也要還原 X-Forwarded-Proto：訪客走 HTTPS、代理到容器是 HTTP，不還原的話 OpenAPI 的 server 網址會是 http，Scalar 的請求會被瀏覽器當成 mixed content 擋掉。
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddCorsInternal(builder.Configuration);

builder.Services.AddEndpoints(Assembly.GetExecutingAssembly());

WebApplication app = builder.Build();

app.MapEndpoints();

// Demo 部署成 Testing 環境：Scalar、migration、seed 與 Development 一致
if (app.Environment.IsDemoEnvironment())
{
    app.MapOpenApiWithScalar();
}

// 啟動時是否 migration：明確設定 Database:ApplyMigrationsOnStartup 時以它為準，
// 沒設才看環境（Development／Testing 會 migrate，Production 不會）
if (app.Configuration.GetValue<bool?>("Database:ApplyMigrationsOnStartup") ?? app.Environment.IsDemoEnvironment())
{
    app.ApplyMigrations();
}

// 本機開發套用 Demo seed（可重複套用）；整合測試會關閉
if (app.Environment.IsDemoEnvironment() && app.Configuration.GetValue<bool>("DemoSeed:ApplyOnStartup"))
{
    using IServiceScope scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DemoSeeder>().ApplyAsync();
}

/*app.MapHealthChecks("health", new HealthCheckOptions
{
    ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
});*/

app.UseForwardedHeaders();

app.UseSecurityHeaders();

app.UseRequestContextLogging();

app.UseSerilogRequestLogging(options =>
{
    // preserveStaticLogger: true 時 Serilog.Log.Logger 仍是靜默 logger，必須明確指定 DI 註冊的 logger
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();

    // 排除 health 端點；5xx 與未處理例外記 Error，其餘記 Information
    options.GetLevel = (httpContext, _, ex) =>
    {
        if (ex is not null)
        {
            return LogEventLevel.Error;
        }

        if (httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
        {
            return LogEventLevel.Verbose;
        }

        return httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
            : LogEventLevel.Information;
    };

    // 確認是 Employee 才記 EmployeeId 與顯示名稱；403 的非 Employee Account 只記 AccountId，絕不記 email 或 token
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        if (RequestLogContext.TryGetEmployee(httpContext, out Guid employeeId, out string displayName))
        {
            diagnosticContext.Set("EmployeeId", employeeId);
            diagnosticContext.Set("EmployeeDisplayName", displayName);
        }
        else if (RequestLogContext.TryGetAccountId(httpContext, out Guid accountId))
        {
            diagnosticContext.Set("AccountId", accountId);
        }
    };
});

app.UseExceptionHandler();

app.UseCors();

// 限流要在驗證之前：沒帶 token 的請求會在授權被 401 擋掉，排在後面就不計入額度；
// 這時還不知道使用者是誰，所以一律以訪客 IP 分組
app.UseRateLimiter();

app.UseAuthentication();

app.UseAuthorization();

app.UseEmployeeLogContext();

// REMARK: If you want to use Controllers, you'll need this.
app.MapControllers();

await app.RunAsync();

// REMARK: Required for functional and integration tests to work.
namespace MeetingRoomSchedule.Api
{
    public partial class Program;
}
