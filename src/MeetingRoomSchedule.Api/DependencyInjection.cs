using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using MeetingRoomSchedule.Api.Authentication;
using MeetingRoomSchedule.Api.Authorization;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Behaviors;
using MeetingRoomSchedule.Api.Common.HealthChecks;
using MeetingRoomSchedule.Api.Common.Messaging;
using MeetingRoomSchedule.Api.Database;
using MeetingRoomSchedule.Api.Features.Auth;
using MeetingRoomSchedule.Api.Features.Bookings;
using MeetingRoomSchedule.Api.Features.DemoOperations;
using MeetingRoomSchedule.Api.Notifications;

namespace MeetingRoomSchedule.Api;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.Scan(scan => scan.FromAssembliesOf(typeof(DependencyInjection))
            .AddClasses(classes => classes.AssignableTo(typeof(IQueryHandler<,>)), publicOnly: false)
                .AsImplementedInterfaces()
                .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(ICommandHandler<>)), publicOnly: false)
                .AsImplementedInterfaces()
                .WithScopedLifetime()
            .AddClasses(classes => classes.AssignableTo(typeof(ICommandHandler<,>)), publicOnly: false)
                .AsImplementedInterfaces()
                .WithScopedLifetime());

        services.TryDecorate(typeof(ICommandHandler<,>), typeof(ValidationDecorator.CommandHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<>), typeof(ValidationDecorator.CommandBaseHandler<>));
        services.TryDecorate(typeof(IQueryHandler<,>), typeof(ValidationDecorator.QueryHandler<,>));

        services.TryDecorate(typeof(IQueryHandler<,>), typeof(LoggingDecorator.QueryHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<,>), typeof(LoggingDecorator.CommandHandler<,>));
        services.TryDecorate(typeof(ICommandHandler<>), typeof(LoggingDecorator.CommandBaseHandler<>));

        services.Scan(scan => scan.FromAssembliesOf(typeof(DependencyInjection))
            .AddClasses(classes => classes.AssignableTo(typeof(IDomainEventHandler<>)), publicOnly: false)
            .AsImplementedInterfaces()
            .WithScopedLifetime());

        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        return services;
    }

    public static IServiceCollection AddPresentation(this IServiceCollection services)
    {
        // REMARK: If you want to use Controllers, you'll need this.
        services.AddControllers();

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = ctx =>
                ctx.ProblemDetails.Extensions["traceId"] = RequestId.Get(ctx.HttpContext));

        return services;
    }

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration) =>
        services
            .AddServices(configuration)
            .AddDatabase(configuration)
            .AddHealthChecks(configuration)
            .AddAuthenticationInternal(configuration)
            .AddAuthorizationInternal();

    private static IServiceCollection AddServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();

        services.AddScoped<INoShowReleaser, NoShowReleaser>();

        services.AddScoped<DemoSeeder>();

        // Demo 登入代理呼叫 Supabase Auth 用的 typed HttpClient
        services.AddHttpClient<SupabaseAuthClient>();

        services.AddSingleton<NoShowReleaseHeartbeat>();

        // 背景排程每分鐘釋放逾時 Booking；NoShowRelease:Enabled=false 可停用（整合測試使用）
        services.AddHostedService(sp => new NoShowReleaseWorker(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<ILogger<NoShowReleaseWorker>>(),
            configuration.GetValue("NoShowRelease:Enabled", true),
            sp.GetRequiredService<NoShowReleaseHeartbeat>()));

        services.AddTransient<IDomainEventsDispatcher, DomainEventsDispatcher>();

        services.AddScoped<IEmailSender, LoggingEmailSender>();

#pragma warning disable EXTEXP0018 // HybridCache is released; the API is stable in .NET 10.
        services.AddHybridCache();
#pragma warning restore EXTEXP0018

        return services;
    }

    private static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        string? connectionString = configuration.GetConnectionString("Database");

        services.AddDbContext<ApplicationDbContext>(
            options => options
                .UseNpgsql(connectionString, npgsqlOptions =>
                    npgsqlOptions.MigrationsHistoryTable(HistoryRepository.DefaultTableName, Schemas.Default))
                .UseSnakeCaseNamingConvention());

        return services;
    }

    private static IServiceCollection AddHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddHealthChecks()
            .AddNpgSql(configuration.GetConnectionString("Database")!, name: "database")
            .AddCheck<NoShowReleaseHealthCheck>("no-show-release");

        return services;
    }

    private static IServiceCollection AddAuthenticationInternal(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // 以 Supabase 專案的 /auth/v1 為 authority，透過 OIDC discovery 取得非對稱公鑰（ADR 0004）
        string supabaseUrl = configuration["Supabase:Url"]!.TrimEnd('/');

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.Authority = $"{supabaseUrl}/auth/v1";
                o.Audience = "authenticated";
                o.MapInboundClaims = false;
            });

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentEmployee, CurrentEmployeeProvider>();

        return services;
    }

    private static IServiceCollection AddAuthorizationInternal(this IServiceCollection services)
    {
        // 預設 policy：已登入且是 Employee；已登入但不是 Employee 回 403，沒帶 token 仍是 401
        services.AddAuthorization(options =>
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new EmployeeRequirement())
                .Build());

        services.AddTransient<IAuthorizationHandler, EmployeeAuthorizationHandler>();

        services.AddScoped<PermissionProvider>();

        services.AddTransient<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddTransient<IAuthorizationPolicyProvider, PermissionAuthorizationPolicyProvider>();

        return services;
    }
}
