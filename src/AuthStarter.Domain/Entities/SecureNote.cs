using AuthStarter.Domain.Common;
using AuthStarter.Domain.Enums;
using AuthStarter.Domain.ValueObjects;

namespace AuthStarter.Domain.Entities;

/// <summary>
/// 內文在靜態儲存時會被加密的筆記（AES-256-GCM）。示範以擁有者為範圍的存取控制（M9，透過
/// <see cref="IOwnedResource"/> 與 resource-based 授權）、原生的 PostgreSQL <see cref="NoteCategory"/> enum，
/// 以及以 jsonb 儲存並建立 GIN 索引的 <see cref="Tags"/> 清單。
/// </summary>
public sealed class SecureNote : IAuditable, IOwnedResource
{
    // EF 具現化建構式。
    private SecureNote()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>筆記的擁有者（指向 Identity 使用者的 FK）。由以資源為基礎的授權機制強制執行（M9）。</summary>
    public Guid OwnerId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    /// <summary>已加密的筆記內文。以 <c>bytea</c> 儲存；由欄位加密器負責加密/解密（M4）。</summary>
    public EncryptedField Content { get; private set; } = default!;

    public NoteCategory Category { get; private set; }

    /// <summary>自由格式的標籤，以 jsonb 持久化儲存，並建立 GIN 索引以支援包含關係查詢。</summary>
    public IReadOnlyList<string> Tags { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public static SecureNote Create(
        Guid ownerId,
        string title,
        EncryptedField content,
        NoteCategory category,
        IReadOnlyList<string>? tags = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            Title = title,
            Content = content,
            Category = category,
            Tags = tags ?? [],
        };
}
