using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace IntegrationTests;

/// <summary>
/// 測試自己產生非對稱金鑰（ES256）並簽發 token，模擬 Supabase；不連線 Supabase。
/// </summary>
public static class TestJwt
{
    public const string Issuer = "http://localhost/auth/v1";
    public const string Audience = "authenticated";

    private static readonly ECDsaSecurityKey SigningKey = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "test-key" };

    private static readonly ECDsaSecurityKey OtherKey = new(ECDsa.Create(ECCurve.NamedCurves.nistP256)) { KeyId = "other-key" };

    /// <summary>驗證端（factory）使用的公鑰。</summary>
    public static SecurityKey ValidationKey => SigningKey;

    public static string Create(Guid sub, string email, SecurityKey? signingKey = null)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = DateTime.UtcNow.AddMinutes(30),
            Claims = new Dictionary<string, object> { ["sub"] = sub.ToString(), ["email"] = email },
            SigningCredentials = new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.EcdsaSha256)
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>用另一把金鑰簽發，模擬簽章無效的 token。</summary>
    public static string CreateWithWrongKey(Guid sub, string email) =>
        Create(sub, email, OtherKey);
}
