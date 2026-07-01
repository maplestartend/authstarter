using System.Globalization;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>以 PHC 編碼雜湊所攜帶的 Argon2id 成本參數。</summary>
internal readonly record struct Argon2Parameters(int MemorySizeKib, int Iterations, int DegreeOfParallelism);

/// <summary>
/// Argon2id 雜湊的 PHC 字串表示法 —
/// <c>$argon2id$v=19$m=&lt;m&gt;,t=&lt;t&gt;,p=&lt;p&gt;$&lt;saltB64&gt;$&lt;hashB64&gt;</c> — 採用
/// 參考規範的無填補（unpadded）標準 base64 編碼。將參數與雜湊一併儲存，可讓驗證以原始成本
/// 重新計算，並讓驗證方判斷何時需要升級已儲存的雜湊。
/// </summary>
internal sealed record Argon2EncodedHash(Argon2Parameters Parameters, byte[] Salt, byte[] Hash)
{
    private const string Algorithm = "argon2id";
    private const int Version = 19; // Argon2 版本 0x13

    // 支援的參數範圍。若已儲存雜湊解析出的值落在這些範圍之外，便視為
    // 格式錯誤（驗證會回傳 Failed），而非容許其在 Argon2 內部拋出例外。
    private const int MinSaltBytes = 8;
    private const int MinHashBytes = 16;
    private const int MaxHashBytes = 512;
    private const int MaxIterations = 64;
    private const int MaxParallelism = 64;
    private const int MaxMemorySizeKib = 1 << 22; // 4 GiB — 遠高於任何實際成本，且不致發生 int 溢位

    public string Encode()
    {
        var saltSegment = ToBase64NoPadding(Salt);
        var hashSegment = ToBase64NoPadding(Hash);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"${Algorithm}$v={Version}$m={Parameters.MemorySizeKib},t={Parameters.Iterations},p={Parameters.DegreeOfParallelism}${saltSegment}${hashSegment}");
    }

    public static bool TryParse(
        string? encoded,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Argon2EncodedHash? result)
    {
        result = null;
        if (string.IsNullOrEmpty(encoded))
        {
            return false;
        }

        // 開頭的 '$' 會產生一個空的第一個元素：["", "argon2id", "v=19", "m=..,t=..,p=..", salt, hash]。
        var parts = encoded.Split('$');
        if (parts.Length != 6 || parts[0].Length != 0 || parts[1] != Algorithm)
        {
            return false;
        }

        if (!TryParseKeyValue(parts[2], "v", out var version) || version != Version)
        {
            return false;
        }

        var costs = parts[3].Split(',');
        if (costs.Length != 3
            || !TryParseKeyValue(costs[0], "m", out var memory)
            || !TryParseKeyValue(costs[1], "t", out var iterations)
            || !TryParseKeyValue(costs[2], "p", out var parallelism))
        {
            return false;
        }

        if (!TryFromBase64NoPadding(parts[4], out var salt) || !TryFromBase64NoPadding(parts[5], out var hash))
        {
            return false;
        }

        var parameters = new Argon2Parameters(memory, iterations, parallelism);
        if (!IsWithinSupportedRange(parameters, salt.Length, hash.Length))
        {
            // 可解析但屬退化情況（例如 m=0、p=0、空雜湊，或會引發溢位的成本）：
            // 予以拒絕，使驗證回傳 Failed，而非在 Argon2 深處拋出例外。
            return false;
        }

        result = new Argon2EncodedHash(parameters, salt, hash);
        return true;
    }

    private static bool IsWithinSupportedRange(Argon2Parameters parameters, int saltLength, int hashLength) =>
        parameters.Iterations is >= 1 and <= MaxIterations
        && parameters.DegreeOfParallelism is >= 1 and <= MaxParallelism
        && parameters.MemorySizeKib >= 8 * parameters.DegreeOfParallelism
        && parameters.MemorySizeKib <= MaxMemorySizeKib
        && saltLength >= MinSaltBytes
        && hashLength >= MinHashBytes
        && hashLength <= MaxHashBytes;

    private static bool TryParseKeyValue(string segment, string key, out int value)
    {
        value = 0;
        var separator = segment.IndexOf('=', StringComparison.Ordinal);
        if (separator <= 0 || !segment.AsSpan(0, separator).SequenceEqual(key))
        {
            return false;
        }

        return int.TryParse(
            segment.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string ToBase64NoPadding(byte[] data) => Convert.ToBase64String(data).TrimEnd('=');

    private static bool TryFromBase64NoPadding(string segment, out byte[] bytes)
    {
        bytes = [];
        var padded = (segment.Length % 4) switch
        {
            0 => segment,
            2 => segment + "==",
            3 => segment + "=",
            _ => null,
        };
        if (padded is null)
        {
            return false;
        }

        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
