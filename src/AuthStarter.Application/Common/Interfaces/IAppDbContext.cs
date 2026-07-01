using AuthStarter.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 面向應用層、位於持久化層之上的 port。只暴露各 use case 所需的彙總（aggregate），
/// 讓 handler 不必直接依賴具體的 <c>AppDbContext</c>（Infrastructure）。
/// 在此處依賴 EF Core 的 <see cref="DbSet{TEntity}"/> 是一個刻意且廣為採用的取捨
/// （與 Jason Taylor 範本相同）：既保留了查詢的表達能力，又不會洩漏 context 型別。
/// </summary>
public interface IAppDbContext
{
    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<SecureNote> SecureNotes { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
