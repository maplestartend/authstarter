using System.Security.Cryptography;
using System.Text;
using AuthStarter.Infrastructure.Identity;
using Konscious.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 一個以 Argon2id（Konscious）為基礎的自訂 <see cref="IPasswordHasher{TUser}"/>。雜湊以
/// 自我描述的 PHC 字串儲存，使得成本參數隨每個雜湊一同保存；驗證時會以
/// 固定時間（<see cref="CryptographicOperations.FixedTimeEquals"/>）重新計算，並在
/// 已儲存的雜湊弱於目前目標成本時，要求 Identity 透明地進行 rehash。一個選用的 pepper（一個保存在
/// 資料庫之外、應用程式範圍的祕密）會以 Argon2 的已知祕密形式混入。
/// </summary>
internal sealed class Argon2PasswordHasher : IPasswordHasher<AppUser>
{
    private readonly PasswordHashingOptions _options;
    private readonly byte[]? _pepper;

    public Argon2PasswordHasher(IOptions<CryptoOptions> options)
    {
        var config = options.Value;
        _options = config.PasswordHashing;
        ValidatePasswordHashingOptions(_options);
        _pepper = DecodePepper(config.PasswordPepper);
    }

    public string HashPassword(AppUser user, string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        var salt = RandomNumberGenerator.GetBytes(_options.SaltSizeBytes);
        var parameters = new Argon2Parameters(
            _options.MemorySizeKib, _options.Iterations, _options.DegreeOfParallelism);
        var hash = Compute(password, salt, parameters, _options.HashSizeBytes);

        return new Argon2EncodedHash(parameters, salt, hash).Encode();
    }

    public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
    {
        ArgumentNullException.ThrowIfNull(providedPassword);

        if (!Argon2EncodedHash.TryParse(hashedPassword, out var parsed))
        {
            return PasswordVerificationResult.Failed;
        }

        byte[] candidate;
        try
        {
            candidate = Compute(providedPassword, parsed.Salt, parsed.Parameters, parsed.Hash.Length);
        }
        catch (InvalidOperationException)
        {
            // 縱深防禦：TryParse 已做過範圍檢查，但絕不讓 Argon2 拋出的例外以 500 形式逸出。
            return PasswordVerificationResult.Failed;
        }
        catch (AggregateException)
        {
            return PasswordVerificationResult.Failed;
        }

        if (!CryptographicOperations.FixedTimeEquals(candidate, parsed.Hash))
        {
            return PasswordVerificationResult.Failed;
        }

        return NeedsRehash(parsed)
            ? PasswordVerificationResult.SuccessRehashNeeded
            : PasswordVerificationResult.Success;
    }

    // 當已儲存的雜湊弱於目前目標時進行 rehash：三個 Argon2 成本參數中任一個的成本較低，
    // 或 salt／hash 大小不同（正規化為設定的大小）。
    private bool NeedsRehash(Argon2EncodedHash stored) =>
        stored.Parameters.MemorySizeKib < _options.MemorySizeKib
        || stored.Parameters.Iterations < _options.Iterations
        || stored.Parameters.DegreeOfParallelism < _options.DegreeOfParallelism
        || stored.Salt.Length != _options.SaltSizeBytes
        || stored.Hash.Length != _options.HashSizeBytes;

    private byte[] Compute(string password, byte[] salt, Argon2Parameters parameters, int hashSizeBytes)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = parameters.MemorySizeKib,
            Iterations = parameters.Iterations,
            DegreeOfParallelism = parameters.DegreeOfParallelism,
        };

        if (_pepper is not null)
        {
            argon2.KnownSecret = _pepper;
        }

        return argon2.GetBytes(hashSizeBytes);
    }

    private static void ValidatePasswordHashingOptions(PasswordHashingOptions options)
    {
        if (options.Iterations < 1)
        {
            throw new InvalidOperationException("Crypto:PasswordHashing:Iterations must be >= 1.");
        }

        if (options.DegreeOfParallelism < 1)
        {
            throw new InvalidOperationException("Crypto:PasswordHashing:DegreeOfParallelism must be >= 1.");
        }

        if (options.MemorySizeKib < 8 * options.DegreeOfParallelism)
        {
            throw new InvalidOperationException(
                "Crypto:PasswordHashing:MemorySizeKib must be >= 8 * DegreeOfParallelism (Argon2 minimum).");
        }

        if (options.SaltSizeBytes < 16)
        {
            throw new InvalidOperationException("Crypto:PasswordHashing:SaltSizeBytes must be >= 16.");
        }

        if (options.HashSizeBytes is < 16 or > 512)
        {
            throw new InvalidOperationException("Crypto:PasswordHashing:HashSizeBytes must be between 16 and 512.");
        }
    }

    private static byte[]? DecodePepper(string? pepper)
    {
        if (string.IsNullOrWhiteSpace(pepper))
        {
            return null;
        }

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(pepper);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException("Crypto:PasswordPepper must be valid base64.", ex);
        }

        if (decoded.Length < 16)
        {
            throw new InvalidOperationException(
                "Crypto:PasswordPepper must decode to at least 16 bytes when set (leave empty to disable).");
        }

        return decoded;
    }
}
