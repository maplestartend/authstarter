namespace AuthStarter.Application.Auth.TwoFactor.Common;

/// <summary>
/// 一組 2FA recovery codes。<strong>僅在啟用或重新產生時回傳一次</strong>——伺服器只存其雜湊，無法再次顯示，
/// 請使用者立即妥善保存。每組 code 只能用一次（用於遺失驗證器時的備援登入）。
/// </summary>
/// <param name="RecoveryCodes">一次性的 recovery codes 清單。</param>
public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);
