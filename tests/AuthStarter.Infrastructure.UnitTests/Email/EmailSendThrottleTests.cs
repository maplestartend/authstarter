using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// EmailSendThrottle 的測試：per-收件者寄信冷卻——公開 demo 的反轟炸／反配額耗盡防線。
/// 冷卻內的重複寄送要被<strong>靜默擋下</strong>（呼叫端照樣回中性成功，維持反列舉）；
/// 不同收件者互不影響；信箱比對不分大小寫與前後空白；冷卻 0 = 停用節流。
/// </summary>
public sealed class EmailSendThrottleTests
{
    /// <summary>可前進的假時鐘（專案慣例是 TimeProvider 注入；測試以子類覆寫 GetUtcNow）。</summary>
    private sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly DateTimeOffset Start = new(2026, 7, 18, 12, 0, 0, TimeSpan.Zero);

    private static (EmailSendThrottle Throttle, MutableTimeProvider Clock) Create(int cooldownSeconds = 60)
    {
        var clock = new MutableTimeProvider(Start);
        var options = Options.Create(new EmailOptions { PerRecipientCooldownSeconds = cooldownSeconds });
        return (new EmailSendThrottle(clock, options), clock);
    }

    [Fact]
    public void FirstSend_IsAllowed()
    {
        var (throttle, _) = Create();

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
    }

    [Fact]
    public void SecondSendWithinCooldown_IsBlocked()
    {
        var (throttle, clock) = Create(cooldownSeconds: 60);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
        clock.Now = Start.AddSeconds(59);

        Assert.False(throttle.TryAcquire("user@example.com", "email-confirmation"));
    }

    [Fact]
    public void SendAfterCooldownElapsed_IsAllowed()
    {
        var (throttle, clock) = Create(cooldownSeconds: 60);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
        clock.Now = Start.AddSeconds(60);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
    }

    [Fact]
    public void BlockedAttempt_DoesNotExtendTheCooldown()
    {
        var (throttle, clock) = Create(cooldownSeconds: 60);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
        clock.Now = Start.AddSeconds(59);
        Assert.False(throttle.TryAcquire("user@example.com", "email-confirmation")); // 不得把冷卻起點往後推
        clock.Now = Start.AddSeconds(61);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
    }

    [Fact]
    public void DifferentRecipients_AreIndependent()
    {
        var (throttle, _) = Create(cooldownSeconds: 60);

        Assert.True(throttle.TryAcquire("a@example.com", "email-confirmation"));
        Assert.True(throttle.TryAcquire("b@example.com", "email-confirmation"));
    }

    [Fact]
    public void RecipientComparison_IgnoresCaseAndSurroundingWhitespace()
    {
        var (throttle, _) = Create(cooldownSeconds: 60);

        Assert.True(throttle.TryAcquire("User@Example.com", "email-confirmation"));

        Assert.False(throttle.TryAcquire(" user@example.com ", "email-confirmation"));
    }

    [Fact]
    public void DifferentPurposes_HaveIndependentCooldowns()
    {
        var (throttle, _) = Create(cooldownSeconds: 60);

        // 註冊後馬上走忘記密碼是正常操作：確認信的冷卻不得吃掉重設信。
        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
        Assert.True(throttle.TryAcquire("user@example.com", "password-reset"));
    }

    [Fact]
    public void CooldownZero_DisablesThrottling()
    {
        var (throttle, _) = Create(cooldownSeconds: 0);

        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
        Assert.True(throttle.TryAcquire("user@example.com", "email-confirmation"));
    }
}
