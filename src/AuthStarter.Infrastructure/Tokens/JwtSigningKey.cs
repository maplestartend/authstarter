namespace AuthStarter.Infrastructure.Tokens;

/// <summary>
/// 把已設定的 base64 簽章金鑰，解碼為原始位元組並驗證其長度，集中於一處——簽發端
/// （<see cref="JwtTokenService"/>）、驗章端（API 的 JwtBearer 設定）與設定驗證器都共用同一段邏輯，
/// 確保三者對同一把金鑰的解讀完全一致。
/// </summary>
public static class JwtSigningKey
{
    /// <summary>HS256 的金鑰下限為 256 bits（32 位元組）——短於此即拒絕。</summary>
    public const int MinKeyBytes = 32;

    /// <summary>嘗試將 base64 金鑰解碼為原始位元組。不會擲回例外；失敗時以 <paramref name="error"/> 回報原因。</summary>
    public static bool TryDecode(string? base64, out byte[] keyBytes, out string error)
    {
        keyBytes = [];

        if (string.IsNullOrWhiteSpace(base64))
        {
            error = "Jwt:SigningKey is not configured. Provide a base64-encoded key (>= 32 bytes) from a secret "
                + "store, or set 'Jwt:AllowEphemeralDevelopmentKey' for local development only.";
            return false;
        }

        try
        {
            keyBytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            error = "Jwt:SigningKey is not valid base64.";
            return false;
        }

        if (keyBytes.Length < MinKeyBytes)
        {
            error = $"Jwt:SigningKey must decode to at least {MinKeyBytes} bytes (256 bits) for HS256; "
                + $"got {keyBytes.Length}.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>解碼已驗證過的金鑰。僅在設定已通過驗證後呼叫（驗證失敗時 <see cref="TryDecode"/> 會先攔下）。</summary>
    public static byte[] Decode(string? base64) =>
        TryDecode(base64, out var keyBytes, out var error)
            ? keyBytes
            : throw new InvalidOperationException(error);
}
