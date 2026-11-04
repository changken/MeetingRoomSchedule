using System.Text.Json.Serialization;
using FluentValidation;
using MeetingRoomSchedule.Api.Common;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Common.Extensions;
using MeetingRoomSchedule.Api.Common.Messaging;

namespace MeetingRoomSchedule.Api.Features.Auth;

/// <summary>
/// Demo 登入代理（ADR 0004）：伺服器端代為呼叫 Supabase 的帳密登入，只回傳 access token 與到期時間。
/// 不提供 refresh，也不檢查 Account 是否已連結 Employee（那是呼叫其他端點時才判斷）。
/// </summary>
public static class Login
{
    public sealed record Command(string Email, string Password) : ICommand<Response>;

    /// <param name="AccessToken">Supabase access token</param>
    /// <param name="ExpiresIn">到期時間（秒）</param>
    public sealed record Response(string AccessToken, int ExpiresIn);

    internal sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(c => c.Email).NotEmpty();
            RuleFor(c => c.Password).NotEmpty();
        }
    }

    internal sealed class Handler(SupabaseAuthClient supabase) : ICommandHandler<Command, Response>
    {
        public async Task<Result<Response>> Handle(Command command, CancellationToken cancellationToken)
        {
            Response? response = await supabase.PasswordLoginAsync(command.Email, command.Password, cancellationToken);

            // 失敗一律同一個錯誤，不轉傳 Supabase 的原始訊息
            return response is null
                ? Result.Failure<Response>(Error.Failure("Auth.InvalidCredentials", "帳號或密碼錯誤"))
                : response;
        }
    }

    public sealed class Endpoint : IEndpoint
    {
        public sealed record Request(string Email, string Password);

        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("auth/login", async (
                Request request,
                ICommandHandler<Command, Response> handler,
                CancellationToken cancellationToken) =>
            {
                Result<Response> result = await handler.Handle(new Command(request.Email, request.Password), cancellationToken);

                return result.Match(
                    Results.Ok,
                    failed => failed.Error.Code == "Auth.InvalidCredentials"
                        ? Results.Problem(
                            title: failed.Error.Code,
                            detail: failed.Error.Description,
                            statusCode: StatusCodes.Status401Unauthorized)
                        : CustomResults.Problem(failed));
            })
            .WithTags("Auth")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitingPolicies.Authentication);
        }
    }
}

/// <summary>呼叫 Supabase Auth 密碼登入的 typed HttpClient。</summary>
public sealed class SupabaseAuthClient(
    HttpClient httpClient, IConfiguration configuration, ILogger<SupabaseAuthClient> logger)
{
    /// <summary>成功回傳 token；Supabase 回錯誤或連線失敗一律回 null。</summary>
    internal async Task<Login.Response?> PasswordLoginAsync(
        string email, string password, CancellationToken cancellationToken)
    {
        string baseUrl = configuration["Supabase:Url"]!.TrimEnd('/');

        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{baseUrl}/auth/v1/token?grant_type=password")
        {
            Content = JsonContent.Create(new { email, password })
        };
        request.Headers.Add("apikey", configuration["Supabase:AnonKey"]);

        try
        {
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            SupabaseTokenResponse? token =
                await response.Content.ReadFromJsonAsync<SupabaseTokenResponse>(cancellationToken);

            return token?.AccessToken is null ? null : new Login.Response(token.AccessToken, token.ExpiresIn);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            // 對外一律 401，但伺服器端記錄原因，方便分辨連線問題與密碼錯誤
            logger.LogWarning(ex, "Supabase 登入呼叫失敗");
            return null;
        }
    }

    private sealed record SupabaseTokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
