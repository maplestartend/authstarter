using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace AuthStarter.Infrastructure.Persistence.ValueGeneration;

/// <summary>
/// 用戶端的主鍵產生器，產生 UUIDv7 值（依時間排序）。與隨機產生的 v4 GUID 不同，v7 主鍵
/// 大致呈單調遞增，因此 B-tree 索引的插入會集中在區域性位置，分頁的破碎程度也遠低許多——
/// 對於 <c>refresh_tokens</c> 這類高寫入量的資料表而言，這是相當可觀的優勢。
/// </summary>
internal sealed class UuidV7ValueGenerator : ValueGenerator<Guid>
{
    /// <summary>產生的值即為永久主鍵，而非之後會被資料儲存體替換掉的暫時佔位值。</summary>
    public override bool GeneratesTemporaryValues => false;

    public override Guid Next(EntityEntry entry) => Guid.CreateVersion7();
}
