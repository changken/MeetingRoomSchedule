using System.Security.Cryptography;
using System.Text;
using MeetingRoomSchedule.Api.Common.Endpoints;
using MeetingRoomSchedule.Api.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MeetingRoomSchedule.Api.Features.DemoOperations;

/// <summary>
/// 每日重置：同一個交易內清掉所有 Booking、idempotency keys 與訪客新增的 Room／Equipment，再套用 seed（還原 Room、Equipment、Employee，重建 seed Booking）。
/// 只在 Development／Testing 環境開放（<see cref="DemoEnvironment.IsDemoEnvironment"/>）。
/// 密鑰放在設定 DemoReset:Secret（部署時提供，不進版控），由 X-Demo-Reset-Secret header 帶入；
/// 沒帶、不對、或部署沒設定密鑰一律回 404，不讓人知道這個端點存在。
/// </summary>
public static class ResetDemo
{
    public const string SecretHeader = "X-Demo-Reset-Secret";

    public sealed class Endpoint : IEndpoint
    {
        public void MapEndpoint(IEndpointRouteBuilder app)
        {
            app.MapPost("demo/reset", async (
                HttpContext httpContext,
                IWebHostEnvironment environment,
                IConfiguration configuration,
                ApplicationDbContext db,
                DemoSeeder seeder,
                CancellationToken cancellationToken) =>
            {
                // 只在 Development／Testing 環境開放；其餘環境即使密鑰正確也當作端點不存在
                if (!environment.IsDemoEnvironment()
                    || !IsSecretValid(configuration["DemoReset:Secret"], httpContext.Request.Headers[SecretHeader].ToString()))
                {
                    return Results.NotFound();
                }

                // DemoSeeder 偵測到已開的交易就會加入，所以刪除與 seed 在同一個交易裡
                await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                // idempotency_keys 要先刪（FK 指向 bookings）
                await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.idempotency_keys", cancellationToken);
                await db.Database.ExecuteSqlAsync($"DELETE FROM meeting.bookings", cancellationToken);
                await seeder.DeleteNonSeedCatalogAsync(cancellationToken);
                await seeder.ApplyAsync(cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                return Results.NoContent();
            })
            .WithTags("Demo")
            .AllowAnonymous()
            .ExcludeFromDescription(); // 不出現在 Scalar：這個端點對訪客「不存在」
        }

        // 未設定密鑰一律拒絕；比較用固定時間，避免從回應時間猜出密鑰
        private static bool IsSecretValid(string? configured, string provided)
        {
            if (string.IsNullOrEmpty(configured))
            {
                return false;
            }

            // 先雜湊成固定長度，FixedTimeEquals 才不會因長度不同而提早結束
            byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes(configured));
            byte[] actual = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
    }
}
