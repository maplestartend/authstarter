using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.SecureNotes.Common;
using ErrorOr;
using Microsoft.EntityFrameworkCore;

namespace AuthStarter.Application.SecureNotes.GetNote;

/// <summary>
/// 載入單篇筆記並解密內文。回傳的 <see cref="NoteResponse"/> 帶 <c>OwnerId</c> 供 controller 做 resource-based 授權。
/// <remarks>
/// 設計取捨：此處依官方 resource-based 授權範式「先載入資源、再授權」，因此解密發生在授權之前。解密純屬<em>行程內</em>，
/// 非擁有者的內文絕不會回傳給用戶端（controller 授權失敗即回 404）。替代做法是於查詢內以擁有者過濾（避免載入他人列），
/// 但那就<em>不</em>會行經 resource-based handler——本里程碑刻意示範後者。
/// </remarks>
/// </summary>
internal sealed class GetNoteQueryHandler(
    IFieldEncryptor fieldEncryptor,
    IAppDbContext dbContext) : IRequestHandler<GetNoteQuery, ErrorOr<NoteResponse>>
{
    private static readonly Error NotFound = Error.NotFound("note.not_found", "Note not found.");

    public async Task<ErrorOr<NoteResponse>> Handle(GetNoteQuery request, CancellationToken cancellationToken)
    {
        var note = await dbContext.SecureNotes
            .AsNoTracking()
            .FirstOrDefaultAsync(note => note.Id == request.NoteId, cancellationToken);

        if (note is null)
        {
            return NotFound;
        }

        var content = fieldEncryptor.Decrypt(SecureNoteFields.Content, note.Content);

        return new NoteResponse(
            note.Id,
            note.OwnerId,
            note.Title,
            content,
            note.Category,
            note.Tags,
            note.CreatedAt,
            note.UpdatedAt);
    }
}
