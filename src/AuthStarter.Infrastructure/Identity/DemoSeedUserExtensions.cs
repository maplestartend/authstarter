using AuthStarter.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AuthStarter.Infrastructure;

/// <summary>
/// 選配的 demo 帳號 seed（config-gated，見 <see cref="DemoSeedUserOptions"/>）：啟用時於啟動流程建立一個
/// 信箱已確認的示範帳號，供公開 demo 直接登入。走既有的 <see cref="UserManager{TUser}"/> 建立路徑，
/// 因此 Argon2id 雜湊、Identity 密碼政策與欄位預設（PII 欄位為 <c>null</c>、無需加密/blind index 寫入）
/// 全部沿用正式註冊的行為。<strong>冪等</strong>：帳號已存在（含並發 replica 搶先建立）即略過。
/// 密碼不符 Identity 政策或其他建立失敗＝擲例外＝啟動快速失敗（絕不帶著壞掉的 demo 設定對外服務）。
/// </summary>
public static class DemoSeedUserExtensions
{
    public static async Task SeedDemoUserAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();

        var options = scope.ServiceProvider.GetRequiredService<IOptions<DemoSeedUserOptions>>().Value;
        if (!options.Enabled)
        {
            return;
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(DemoSeedUserExtensions));

        // 冪等：帳號已存在（前次啟動已建立）即不動它——不重設密碼、不覆寫任何狀態。
        if (await userManager.FindByEmailAsync(options.Email) is not null)
        {
            logger.LogInformation("Demo seed user already exists; skipping (Email={Email})", options.Email);
            return;
        }

        // EmailConfirmed=true：demo 帳號要能直接登入（RequireConfirmedEmail=true 會擋未確認的信箱），
        // 與整合測試植入已確認使用者的做法一致。
        var user = new AppUser { UserName = options.Email, Email = options.Email, EmailConfirmed = true };

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, options.Password);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // 並發競態：多個 replica 同時啟動、同時通過 FindByEmailAsync 的檢查後，輸家會撞上
            // NormalizedEmail 的 DB 唯一索引。帳號已由贏家建立＝目的已達成，視同冪等略過。
            logger.LogInformation("Demo seed user was created concurrently by another replica; skipping");
            return;
        }

        if (!result.Succeeded)
        {
            // 密碼政策不符等建立失敗＝設定錯誤，快速失敗（訊息只含錯誤描述，絕不含密碼本身）。
            var errors = string.Join("; ", result.Errors.Select(error => $"{error.Code}: {error.Description}"));
            throw new InvalidOperationException(
                $"Demo:SeedUser is enabled but the demo user could not be created: {errors}");
        }

        logger.LogInformation("Demo seed user created (Email={Email})", options.Email);
    }

    // 與 IdentityService 的判斷一致：例外鏈中的 PostgreSQL 唯一性違反（SqlState 23505）。
    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
