using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace Identity.Infrastructure.Auth;

/// <summary>Opaque refresh tokens: 32 random bytes, base64url. Only the SHA-256 hash is ever stored.</summary>
internal static class RefreshTokens
{
    public static (string Token, byte[] Hash) Create()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string token = WebEncoders.Base64UrlEncode(bytes);
        return (token, Hash(token));
    }

    public static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
}
