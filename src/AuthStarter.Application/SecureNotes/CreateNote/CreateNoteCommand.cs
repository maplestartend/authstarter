using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.SecureNotes.Common;
using AuthStarter.Domain.Enums;
using ErrorOr;

namespace AuthStarter.Application.SecureNotes.CreateNote;

/// <summary>
/// 建立一篇筆記。內文會以 AES-256-GCM 在靜態儲存前加密（<c>IFieldEncryptor</c>）。<see cref="UserId"/>（擁有者）
/// <strong>一律由 controller 從 access token 覆寫</strong>（<c>with { UserId = GetUserId() }</c>），不接受請求主體指定，以防越權。
/// </summary>
/// <param name="Title">標題。</param>
/// <param name="Content">內文明文（將被加密儲存）。</param>
/// <param name="Category">分類。</param>
/// <param name="Tags">標籤（可省略）。</param>
public sealed record CreateNoteCommand(
    string Title,
    string Content,
    NoteCategory Category,
    IReadOnlyList<string>? Tags = null) : IRequest<ErrorOr<CreatedNoteResponse>>
{
    /// <summary>擁有者使用者 id；由 controller 以 access token 的 sub 覆寫（不繫結自請求主體）。</summary>
    public Guid UserId { get; init; }
}
