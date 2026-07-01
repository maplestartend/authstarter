namespace AuthStarter.Domain.Common;

/// <summary>
/// 標記一個「歸屬於某使用者」的資源，供以資源為基礎的授權（resource-based authorization）判斷擁有權。
/// 由 Api 的 <c>ResourceOwnerAuthorizationHandler</c> 比對目前使用者的 <c>sub</c> 與此 <see cref="OwnerId"/>，
/// 表達 roles/claims 表達不了的「只有擁有者能存取」規則（M9）。
/// </summary>
public interface IOwnedResource
{
    /// <summary>資源擁有者的使用者 id（指向 Identity 使用者）。</summary>
    Guid OwnerId { get; }
}
