using AuthStarter.Application.Common.Interfaces;
using AuthStarter.Application.Common.Messaging;
using AuthStarter.Application.SecureNotes.Common;
using AuthStarter.Domain.Entities;
using ErrorOr;

namespace AuthStarter.Application.SecureNotes.CreateNote;

/// <summary>
/// 建立筆記：以 <see cref="IFieldEncryptor"/> 將內文加密成不透明的 <c>EncryptedField</c>（AAD 綁定欄位名），
/// 再經 <see cref="IAppDbContext"/> 持久化（內文以 <c>bytea</c> 密文落地，DB 永遠看不到明文）。擁有者為權杖中的使用者。
/// </summary>
internal sealed class CreateNoteCommandHandler(
    IFieldEncryptor fieldEncryptor,
    IAppDbContext dbContext) : IRequestHandler<CreateNoteCommand, ErrorOr<CreatedNoteResponse>>
{
    public async Task<ErrorOr<CreatedNoteResponse>> Handle(CreateNoteCommand request, CancellationToken cancellationToken)
    {
        var content = fieldEncryptor.Encrypt(SecureNoteFields.Content, request.Content);
        var note = SecureNote.Create(request.UserId, request.Title, content, request.Category, request.Tags);

        dbContext.SecureNotes.Add(note);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CreatedNoteResponse(note.Id);
    }
}
