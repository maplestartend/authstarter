using System.Collections.Concurrent;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.Email;

/// <summary>
/// per-收件者寄信冷卻：同一收件信箱、<strong>同一用途</strong>（confirmation／reset 各自獨立——
/// 註冊後馬上走忘記密碼是正常操作，不得互相搶名額）在 <see cref="EmailOptions.PerRecipientCooldownSeconds"/>
/// 內只放行一封。公開 demo 的反轟炸／反配額耗盡防線——被擋下的寄送由呼叫端<strong>靜默略過</strong>
/// （端點照樣回中性成功，維持反列舉）。單機記憶體實作（Singleton + ConcurrentDictionary）；多 replica
/// 時各自計數，屬樣板的既知取捨。被擋下的嘗試<strong>不會</strong>往後推冷卻起點（否則攻擊者可讓受害者
/// 永遠收不到信）。
/// </summary>
internal sealed class EmailSendThrottle(TimeProvider timeProvider, IOptions<EmailOptions> options)
{
    // key = 正規化信箱；value = 上次放行的時間戳。demo 規模下不設上限；超過門檻時剔除已過冷卻的舊項，
    // 避免長時間執行無界成長。
    private const int PruneThreshold = 10_000;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAllowed = new();
    private readonly EmailOptions _options = options.Value;

    /// <summary>冷卻已過（或未啟用節流）回傳 true 並記下放行時間；冷卻中回傳 false。</summary>
    public bool TryAcquire(string email, string purpose)
    {
        var cooldown = TimeSpan.FromSeconds(_options.PerRecipientCooldownSeconds);
        if (cooldown <= TimeSpan.Zero)
        {
            return true;
        }

        var key = $"{purpose}\n{email.Trim().ToUpperInvariant()}";
        var now = timeProvider.GetUtcNow();

        if (_lastAllowed.Count > PruneThreshold)
        {
            Prune(now, cooldown);
        }

        while (true)
        {
            if (!_lastAllowed.TryGetValue(key, out var last))
            {
                if (_lastAllowed.TryAdd(key, now))
                {
                    return true;
                }

                continue; // 併發下被別人先加入 → 重讀後走冷卻判斷
            }

            if (now - last < cooldown)
            {
                return false;
            }

            if (_lastAllowed.TryUpdate(key, now, last))
            {
                return true;
            }
            // 併發下另一執行緒剛更新過 → 重讀（下一輪多半落入冷卻中）
        }
    }

    private void Prune(DateTimeOffset now, TimeSpan cooldown)
    {
        foreach (var entry in _lastAllowed)
        {
            if (now - entry.Value >= cooldown)
            {
                // 只在值未變時移除，避免砍掉剛更新的項目。
                ((ICollection<KeyValuePair<string, DateTimeOffset>>)_lastAllowed).Remove(entry);
            }
        }
    }
}
