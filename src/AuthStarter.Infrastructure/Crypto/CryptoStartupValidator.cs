using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 在主機啟動時解析一次 crypto 的 Singleton，讓設定錯誤的部署能在此處快速失敗（fail fast），
/// 而不是順利啟動後，直到第一個觸及加密的請求才拋出 500。
/// 在 Development 環境中，臨時金鑰（ephemeral-key）的後備機制會讓此驗證成功；在 Production 環境中（沒有臨時金鑰），
/// 若 DEK／blind index 金鑰／pepper 遺失或無效，便會以明確的錯誤中止啟動。
/// </summary>
internal sealed class CryptoStartupValidator(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // 強制立即執行每個 Singleton 的建構函式（以及其設定驗證）。
        _ = services.GetRequiredService<IKeyProvider>();
        _ = services.GetRequiredService<IFieldEncryptor>();
        _ = services.GetRequiredService<IBlindIndex>();
        _ = services.GetRequiredService<IPasswordHasher<AppUser>>();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
