using AuthStarter.Domain.Enums;
using Npgsql;

namespace AuthStarter.Infrastructure.Persistence;

/// <summary>
/// 建構共用的具連線池 Npgsql data source，並套用模型所依賴的映射：動態 JSON
/// （讓集合以 jsonb 持久化）以及原生的 <see cref="NoteCategory"/> 列舉。集中於單一處
/// 維護，並由執行期的 DI 註冊與設計時工廠共同使用，因此兩者永遠不會分歧。
/// </summary>
internal static class AppDataSource
{
    /// <summary>支撐 <see cref="NoteCategory"/> 的 PostgreSQL 型別名稱；與 <c>HasPostgresEnum</c> 共用。</summary>
    public const string NoteCategoryPgType = "note_category";

    public static NpgsqlDataSource Build(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.EnableDynamicJson();
        builder.MapEnum<NoteCategory>(NoteCategoryPgType);
        return builder.Build();
    }
}
