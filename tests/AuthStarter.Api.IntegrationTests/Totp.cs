using System.Globalization;
using System.Security.Cryptography;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 測試端的 RFC 6238 TOTP 計算工具。Identity 的 authenticator provider 只「驗證」而不「產生」code（code 本應由
/// 使用者的驗證器 app 算出），故 2FA 端到端測試須以共享密鑰自行算出當下有效的 TOTP——等同模擬一台驗證器 app。
/// </summary>
internal static class Totp
{
    /// <summary>由 Identity 產生的 Base32 共享密鑰算出當下有效的 6 碼 TOTP（HMAC-SHA1、30 秒時間步，與 Identity 預設相符）。</summary>
    public static string Compute(string base32Key)
    {
        var keyBytes = Base32Decode(base32Key);
        var timestep = (long)((DateTimeOffset.UtcNow - DateTimeOffset.UnixEpoch).TotalSeconds / 30);

        var counter = new byte[8];
        var value = timestep;
        for (var i = 7; i >= 0; i--)
        {
            counter[i] = (byte)(value & 0xff);
            value >>= 8;
        }

#pragma warning disable CA5350 // RFC 6238 TOTP 規定使用 HMAC-SHA1（驗證器 app 預設亦為 SHA1）；此為測試端計算合法 code
        using var hmac = new HMACSHA1(keyBytes);
#pragma warning restore CA5350
        var hash = hmac.ComputeHash(counter);

        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | ((hash[offset + 1] & 0xff) << 16)
            | ((hash[offset + 2] & 0xff) << 8)
            | (hash[offset + 3] & 0xff);

        return (binary % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    // RFC 4648 Base32 解碼（大寫、無 padding），對應 Identity 產生的 authenticator 共享密鑰格式。
    private static byte[] Base32Decode(string input)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var normalized = input.Trim().TrimEnd('=').ToUpperInvariant();

        var bits = 0;
        var accumulator = 0;
        var output = new List<byte>(normalized.Length * 5 / 8);
        foreach (var c in normalized)
        {
            var index = alphabet.IndexOf(c, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            accumulator = (accumulator << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((accumulator >> (bits - 8)) & 0xff));
                bits -= 8;
            }
        }

        return [.. output];
    }
}
