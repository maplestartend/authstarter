namespace AuthStarter.Infrastructure.Crypto;

/// <summary>
/// 向欄位加密器提供對稱式資料加密金鑰（DEK）。這是 Infrastructure 內部的職責：
/// Application 層永遠只會看到 <see cref="Application.Common.Interfaces.IFieldEncryptor"/>。
/// 新資料會以 <see cref="CurrentKey"/> 加密；既有資料則透過 <see cref="GetKey"/>，
/// 以其酬載中內嵌的 key id 來解密，這正是讓金鑰輪替成本低廉的關鍵。
/// </summary>
internal interface IKeyProvider
{
    /// <summary>目前使用中的金鑰，用於加密新資料。</summary>
    DataKey CurrentKey { get; }

    /// <summary>依 id 解析金鑰（可能是已輪替淘汰的金鑰）。若該 id 未知則擲出例外。</summary>
    DataKey GetKey(string keyId);
}

/// <summary>一把資料加密金鑰及其 id。其位元組為原始的 32 位元組 AES-256 金鑰。</summary>
internal sealed record DataKey(string KeyId, byte[] Key);
