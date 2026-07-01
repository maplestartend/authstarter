using AuthStarter.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AuthStarter.Infrastructure.Persistence.Converters;

/// <summary>
/// 告訴 EF Core 如何比較與快照 <see cref="EncryptedField"/> 值（一種採用以內容為基礎相等性的參考型別）。
/// 若缺少此項，變更追蹤會退回使用參考相等性，並可能漏掉對加密欄位的更新。
/// </summary>
internal sealed class EncryptedFieldComparer : ValueComparer<EncryptedField>
{
    public EncryptedFieldComparer()
        : base(
            (left, right) => left == null ? right == null : left.Equals(right),
            field => field.GetHashCode(),
            field => EncryptedField.FromCipher(field.ToCipher()))
    {
    }
}
