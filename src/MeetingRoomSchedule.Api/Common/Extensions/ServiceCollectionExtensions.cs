using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;

namespace MeetingRoomSchedule.Api.Common.Extensions;

internal static class ServiceCollectionExtensions
{
    internal static IServiceCollection AddOpenApiWithAuth(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();

            // Vertical Slice 的嵌套 DTO（如 CreateRoom.Endpoint.Request）預設 schema ID 只取短名稱，
            // 多個 slice 的 Request/Response/Command 會撞名。改用外層 slice class 名稱做前綴，跳過 Endpoint。
            options.CreateSchemaReferenceId = CreateSchemaReferenceId;
        });

        return services;
    }

    /// <summary>
    /// 嵌套類別的 schema ID 加上外層 slice 名稱做前綴（跳過 Endpoint），
    /// 例如 CreateRoom.Endpoint.Request → CreateRoomRequest。
    /// </summary>
    private static string? CreateSchemaReferenceId(JsonTypeInfo typeInfo)
    {
        string? id = OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
        if (id is null)
        {
            return null;
        }

        Stack<string> prefixes = new();
        for (Type? declaringType = typeInfo.Type.DeclaringType; declaringType is not null; declaringType = declaringType.DeclaringType)
        {
            if (declaringType.Name != "Endpoint")
            {
                prefixes.Push(declaringType.Name);
            }
        }

        return string.Concat(prefixes) + id;
    }

    internal static IServiceCollection AddCorsInternal(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy
                .WithOrigins(configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .WithExposedHeaders(RequestId.HeaderName)
                // 前端與 API 不同網域，每個帶 Authorization 的請求都要先 preflight；
                // 讓瀏覽器快取結果。7200 秒是 Chrome 的上限，設更大也會被截到這個值
                .SetPreflightMaxAge(TimeSpan.FromSeconds(7200))));

        return services;
    }
}
