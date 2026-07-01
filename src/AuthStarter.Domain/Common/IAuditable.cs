namespace AuthStarter.Domain.Common;

/// <summary>
/// 標記一個帶有建立/修改時間戳記的實體。持久化層的稽核 interceptor 會在 <c>SaveChanges</c>
/// 時自動寫入這些值，因此處理常式永遠不需要手動設定它們。
/// </summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}
