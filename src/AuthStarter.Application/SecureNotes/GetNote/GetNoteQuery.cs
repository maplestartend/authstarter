using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.SecureNotes.Common;
using ErrorOr;

namespace AuthStarter.Application.SecureNotes.GetNote;

/// <summary>
/// 取得單篇筆記（內文解密）。<strong>不</strong>在此處過濾擁有者——擁有權由 controller 以 resource-based 授權
/// （<c>ResourceOwnerAuthorizationHandler</c>）針對回傳資源的 <c>OwnerId</c> 強制執行（M9 talking point）。
/// 找不到回 <see cref="ErrorType.NotFound"/>。
/// </summary>
/// <param name="NoteId">筆記 id。</param>
public sealed record GetNoteQuery(Guid NoteId) : IRequest<ErrorOr<NoteResponse>>;
