using Scalar.AspNetCore;
using FluentValidation;
using System.Reflection;
using HealthChecks.UI.Client;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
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

builder.Services.AddCorsInternal(builder.Configuration);

builder.Services.AddEndpoints(Assembly.GetExecutingAssembly());

WebApplication app = builder.Build();

app.MapEndpoints();

// Demo 部署成 Testing 環境：Scalar、migration、seed 與 Development 一致
if (app.Environment.IsDemoEnvironment())
{
    app.MapOpenApiWithScalar();

    app.ApplyMigrations();

    // 本機開發套用 Demo seed（可重複套用）；整合測試會關閉
    if (app.Configuration.GetValue<bool>("DemoSeed:ApplyOnStartup"))
    {
        using IServiceScope scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DemoSeeder>().ApplyAsync();
    }
}

/*app.MapHealthChecks("health", new HealthCheckOptions
{
    ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
});*/

app.UseSecurityHeaders();

app.UseRequestContextLogging();

//app.UseSerilogRequestLogging();

app.UseExceptionHandler();

app.UseCors();

app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

// REMARK: If you want to use Controllers, you'll need this.
app.MapControllers();

await app.RunAsync();

// REMARK: Required for functional and integration tests to work.
namespace MeetingRoomSchedule.Api
{
    public partial class Program;
}
