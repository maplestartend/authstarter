namespace AuthStarter.Domain.Enums;

/// <summary>
/// 對 <see cref="Entities.SecureNote"/> 進行的粗略分類。以原生的 PostgreSQL
/// enum 型別（而非 int）儲存，使資料庫具有自我描述性，且在 schema 層級限制可用的值。
/// </summary>
public enum NoteCategory
{
    Personal,
    Work,
    Finance,
    Other,
}
