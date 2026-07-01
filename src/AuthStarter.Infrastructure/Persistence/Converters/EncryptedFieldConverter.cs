using AuthStarter.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AuthStarter.Infrastructure.Persistence.Converters;

/// <summary>
/// 將 <see cref="EncryptedField"/> 值物件對應至 PostgreSQL 的 <c>bytea</c> 欄位（雙向轉換）。這些位元組
/// 已經是密文——此 converter 只負責搬移它們。加密發生在 field encryptor（M4），
/// 絕不會在此處進行，因此資料庫永遠只會看到無法解讀的 blob。
/// </summary>
internal sealed class EncryptedFieldConverter : ValueConverter<EncryptedField, byte[]>
{
    public EncryptedFieldConverter()
        : base(field => field.ToCipher(), bytes => EncryptedField.FromCipher(bytes))
    {
    }
}
