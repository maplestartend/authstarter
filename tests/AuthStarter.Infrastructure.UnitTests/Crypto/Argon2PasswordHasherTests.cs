using System.Security.Cryptography;
using AuthStarter.Infrastructure.Crypto;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Crypto;

public sealed class Argon2PasswordHasherTests
{
    // Identity 會傳入使用者，但我們的 Argon2id hasher 並不依賴它。
    private static readonly AppUser User = new();

    private static Argon2PasswordHasher CreateHasher(
        int memoryKib = 4096,
        int iterations = 1,
        int parallelism = 1,
        string? pepper = null,
        int saltSize = 16,
        int hashSize = 32)
    {
        var options = Options.Create(new CryptoOptions
        {
            PasswordPepper = pepper,
            PasswordHashing = new PasswordHashingOptions
            {
                MemorySizeKib = memoryKib,
                Iterations = iterations,
                DegreeOfParallelism = parallelism,
                SaltSizeBytes = saltSize,
                HashSizeBytes = hashSize,
            },
        });

        return new Argon2PasswordHasher(options);
    }

    // 以任意（可能是退化的）參數／大小建立一個語法上有效的 PHC 字串。
    private static string Phc(int m, int t, int p, int saltLen = 16, int hashLen = 32)
    {
        static string B64(int length) => Convert.ToBase64String(new byte[length]).TrimEnd('=');
        return $"$argon2id$v=19$m={m},t={t},p={p}${B64(saltLen)}${B64(hashLen)}";
    }

    [Fact]
    public void HashPassword_produces_an_argon2id_phc_encoded_string_carrying_its_parameters()
    {
        var hasher = CreateHasher(memoryKib: 4096, iterations: 1, parallelism: 1);

        var hash = hasher.HashPassword(User, "correct horse battery staple");

        Assert.StartsWith("$argon2id$v=19$", hash);
        Assert.Contains("m=4096,t=1,p=1", hash);
    }

    [Fact]
    public void HashPassword_uses_a_random_salt_so_the_same_password_hashes_differently_each_time()
    {
        var hasher = CreateHasher();

        var first = hasher.HashPassword(User, "same-password");
        var second = hasher.HashPassword(User, "same-password");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void VerifyHashedPassword_succeeds_for_the_correct_password()
    {
        var hasher = CreateHasher();
        var hash = hasher.HashPassword(User, "s3cret-pass");

        var result = hasher.VerifyHashedPassword(User, hash, "s3cret-pass");

        Assert.Equal(PasswordVerificationResult.Success, result);
    }

    [Fact]
    public void VerifyHashedPassword_fails_for_a_wrong_password()
    {
        var hasher = CreateHasher();
        var hash = hasher.HashPassword(User, "s3cret-pass");

        var result = hasher.VerifyHashedPassword(User, hash, "wrong-pass");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Fact]
    public void VerifyHashedPassword_returns_Failed_for_a_malformed_hash_rather_than_throwing()
    {
        var hasher = CreateHasher();

        var result = hasher.VerifyHashedPassword(User, "not-a-valid-phc-string", "whatever");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Fact]
    public void VerifyHashedPassword_signals_rehash_when_the_stored_cost_is_below_the_current_target()
    {
        var weak = CreateHasher(memoryKib: 4096, iterations: 1);
        var hash = weak.HashPassword(User, "p@ss");

        var strong = CreateHasher(memoryKib: 8192, iterations: 3);
        var result = strong.VerifyHashedPassword(User, hash, "p@ss");

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, result);
    }

    [Fact]
    public void VerifyHashedPassword_returns_Success_when_the_stored_cost_matches_the_target()
    {
        var hasher = CreateHasher(memoryKib: 8192, iterations: 2);
        var hash = hasher.HashPassword(User, "p@ss");

        var result = hasher.VerifyHashedPassword(User, hash, "p@ss");

        Assert.Equal(PasswordVerificationResult.Success, result);
    }

    [Fact]
    public void A_hash_made_with_a_pepper_does_not_verify_without_the_pepper()
    {
        var pepper = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var withPepper = CreateHasher(pepper: pepper);
        var withoutPepper = CreateHasher(pepper: null);

        var hash = withPepper.HashPassword(User, "p@ss");

        Assert.Equal(PasswordVerificationResult.Success, withPepper.VerifyHashedPassword(User, hash, "p@ss"));
        Assert.Equal(PasswordVerificationResult.Failed, withoutPepper.VerifyHashedPassword(User, hash, "p@ss"));
    }

    [Theory]
    [InlineData(0, 0, 0)]            // 記憶體／迭代次數／平行度皆為零
    [InlineData(65536, 0, 1)]       // 迭代次數為零
    [InlineData(65536, 3, 0)]       // 平行度為零
    [InlineData(1, 3, 1)]           // 記憶體低於 Argon2 最小值
    [InlineData(2147483647, 3, 1)]  // 會引發溢位的記憶體
    public void VerifyHashedPassword_returns_Failed_for_a_parseable_but_degenerate_hash(int m, int t, int p)
    {
        var hasher = CreateHasher();

        var result = hasher.VerifyHashedPassword(User, Phc(m, t, p), "whatever");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Theory]
    [InlineData(0)]   // 空的 hash 區段
    [InlineData(8)]   // hash 短於 16-byte 下限
    public void VerifyHashedPassword_returns_Failed_for_an_out_of_range_hash_size(int hashLen)
    {
        var hasher = CreateHasher();

        var result = hasher.VerifyHashedPassword(User, Phc(65536, 3, 1, hashLen: hashLen), "whatever");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("$argon2i$v=19$m=65536,t=3,p=1$AAAA$AAAA")]    // 演算法錯誤
    [InlineData("$argon2id$v=16$m=65536,t=3,p=1$AAAA$AAAA")]   // 版本錯誤
    [InlineData("$argon2id$v=19$m=65536,t=3$AAAA$AAAA")]       // 缺少 p 成本欄位
    [InlineData("$argon2id$v=19$m=-1,t=3,p=1$AAAA$AAAA")]      // 負值（有號）成本
    [InlineData("$argon2id$v=19$m=65536,t=3,p=1$@@@@$AAAA")]   // 無效的 base64 salt
    [InlineData("$argon2id$v=19$m=65536,t=3,p=1$AAAA$BBBB$CC")] // 多出的 '$' 區段
    public void VerifyHashedPassword_returns_Failed_for_a_structurally_invalid_phc_string(string stored)
    {
        var hasher = CreateHasher();

        var result = hasher.VerifyHashedPassword(User, stored, "x");

        Assert.Equal(PasswordVerificationResult.Failed, result);
    }

    [Fact]
    public void Rehash_is_needed_when_only_iterations_increase()
    {
        var stored = CreateHasher(memoryKib: 8192, iterations: 2).HashPassword(User, "p");
        var target = CreateHasher(memoryKib: 8192, iterations: 3);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Fact]
    public void Rehash_is_needed_when_only_memory_increases()
    {
        var stored = CreateHasher(memoryKib: 8192, iterations: 2).HashPassword(User, "p");
        var target = CreateHasher(memoryKib: 16384, iterations: 2);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Fact]
    public void Rehash_is_needed_when_only_parallelism_increases()
    {
        var stored = CreateHasher(memoryKib: 8192, iterations: 2, parallelism: 1).HashPassword(User, "p");
        var target = CreateHasher(memoryKib: 8192, iterations: 2, parallelism: 2);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Fact]
    public void Rehash_is_needed_when_only_the_salt_size_changes()
    {
        var stored = CreateHasher(saltSize: 16).HashPassword(User, "p");
        var target = CreateHasher(saltSize: 24);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Fact]
    public void Rehash_is_needed_when_only_the_hash_size_changes()
    {
        var stored = CreateHasher(hashSize: 32).HashPassword(User, "p");
        var target = CreateHasher(hashSize: 48);

        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Fact]
    public void Rehash_is_not_needed_when_the_stored_parallelism_is_higher_than_the_target()
    {
        // 已儲存的較強 hash 絕不可被降級——在平行度條件上釘住 '<'（而非 '!='）。
        var stored = CreateHasher(memoryKib: 8192, iterations: 2, parallelism: 2).HashPassword(User, "p");
        var target = CreateHasher(memoryKib: 8192, iterations: 2, parallelism: 1);

        Assert.Equal(PasswordVerificationResult.Success, target.VerifyHashedPassword(User, stored, "p"));
    }

    [Theory]
    [InlineData(0, 1, 16, 32)]   // 迭代次數 < 1
    [InlineData(1, 0, 16, 32)]   // 平行度 < 1
    [InlineData(1, 1, 8, 32)]    // salt 大小 < 16
    [InlineData(1, 1, 16, 8)]    // hash 大小 < 16
    public void Constructor_rejects_out_of_range_password_hashing_options(int t, int p, int saltSize, int hashSize)
    {
        Assert.Throws<InvalidOperationException>(
            () => CreateHasher(memoryKib: 4096, iterations: t, parallelism: p, saltSize: saltSize, hashSize: hashSize));
    }

    [Fact]
    public void Constructor_rejects_memory_below_the_argon2_minimum()
    {
        Assert.Throws<InvalidOperationException>(() => CreateHasher(memoryKib: 4, parallelism: 1));
    }

    [Fact]
    public void Constructor_rejects_a_pepper_shorter_than_the_minimum()
    {
        Assert.Throws<InvalidOperationException>(
            () => CreateHasher(pepper: Convert.ToBase64String(new byte[8])));
    }
}
