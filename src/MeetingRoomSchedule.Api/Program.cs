using Scalar.AspNetCore;
using FluentValidation;
using System.Reflection;
using HealthChecks.UI.Client;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;
using MeetingRoomSchedule.Api;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Features.DemoOperations;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

//builder.Host.UseSerilog((context, loggerConfig) => loggerConfig.ReadFrom.Configuration(context.Configuration));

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

//app.UseSerilogRequestLogging();

app.UseExceptionHandler();

app.UseCors();

// 限流要在驗證之前：沒帶 token 的請求會在授權被 401 擋掉，排在後面就不計入額度；
// 這時還不知道使用者是誰，所以一律以訪客 IP 分組
app.UseRateLimiter();

app.UseAuthentication();

app.UseAuthorization();

// REMARK: If you want to use Controllers, you'll need this.
app.MapControllers();

await app.RunAsync();

// REMARK: Required for functional and integration tests to work.
namespace MeetingRoomSchedule.Api
{
    public partial class Program;
}
