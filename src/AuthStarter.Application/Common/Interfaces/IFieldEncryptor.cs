using AuthStarter.Domain.ValueObjects;

namespace AuthStarter.Application.Common.Interfaces;

/// <summary>
/// 使用 AES-256-GCM (AEAD) 對靜態儲存的個別敏感欄位 (PII) 進行加密與解密。
/// Application 層僅依賴此 port；具體的 envelope encryption 與金鑰處理位於
/// Infrastructure (M4)。<c>fieldName</c> 會綁定為 GCM 的 associated data (AAD)，
/// 因此為某個邏輯欄位產生的密文無法被悄悄重放到另一個欄位。
/// </summary>
public interface IFieldEncryptor
{
    /// <summary>為指定名稱的欄位加密 <paramref name="plaintext"/>，並回傳一個不透明的 payload。</summary>
    EncryptedField Encrypt(string fieldName, string plaintext);

    /// <summary>
    /// 解密先前由 <see cref="Encrypt"/> 針對相同 <paramref name="fieldName"/> 所產生的
    /// payload。若遇到資料遭竄改、欄位名稱錯誤或未知金鑰，會擲回例外——
    /// 失敗絕不會被吞掉而回傳 null 或空值結果。
    /// </summary>
    string Decrypt(string fieldName, EncryptedField field);
}
