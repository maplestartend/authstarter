namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 對正規化後的值計算具決定性、帶金鑰的 HMAC，讓經 AES-GCM 加密的欄位仍可以透過完全相等的條件
/// 進行查詢（例如以 email 尋找使用者）。加密欄位本身是不透明且無法建立索引的；blind index 則
/// 與它並排存放。所使用的金鑰獨立於欄位加密金鑰，因此其中一者外洩並不會削弱另一者的安全性。
/// </summary>
public interface IBlindIndex
{
    /// <summary>回傳正規化後的 <paramref name="value"/> 的 32 位元組 HMAC-SHA256。</summary>
    byte[] Compute(string value);
}
