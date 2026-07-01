using AuthStarter.Domain.Common;
using AuthStarter.Domain.Enums;

namespace AuthStarter.Application.SecureNotes.Common;

/// <summary>欄位加密所用的邏輯欄位名稱；同時是 AES-GCM 的 AAD（綁定密文到此欄位，防跨欄位重放）。加解密必須使用相同名稱。</summary>
internal static class SecureNoteFields
{
    public const string Content = "secure_note.content";
}

/// <summary>建立筆記成功後回傳新筆記的 id（供 <c>201 Created</c> 的 Location 指向 GetNote）。</summary>
/// <param name="Id">新建立的筆記 id。</param>
public sealed record CreatedNoteResponse(Guid Id);

/// <summary>
/// 單篇筆記的完整內容（內文已解密）。實作 <see cref="IOwnedResource"/>，供 controller 以 resource-based 授權
/// 確認目前使用者為擁有者後才回傳。
/// </summary>
/// <param name="Id">筆記 id。</param>
/// <param name="OwnerId">擁有者使用者 id（授權判斷用）。</param>
/// <param name="Title">標題。</param>
/// <param name="Content">已解密的內文。</param>
/// <param name="Category">分類。</param>
/// <param name="Tags">標籤。</param>
/// <param name="CreatedAt">建立時間（UTC）。</param>
/// <param name="UpdatedAt">最後更新時間（UTC）。</param>
public sealed record NoteResponse(
    Guid Id,
    Guid OwnerId,
    string Title,
    string Content,
    NoteCategory Category,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt) : IOwnedResource;

/// <summary>清單用的筆記摘要（<strong>不</strong>含內文，避免在列表中對整頁逐筆解密）。</summary>
/// <param name="Id">筆記 id。</param>
/// <param name="Title">標題。</param>
/// <param name="Category">分類。</param>
/// <param name="Tags">標籤。</param>
/// <param name="CreatedAt">建立時間（UTC）。</param>
public sealed record NoteSummary(
    Guid Id,
    string Title,
    NoteCategory Category,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt);
