using AuthStarter.Application.Auth.ConfirmEmail;
using AuthStarter.Application.Auth.ForgotPassword;
using AuthStarter.Application.Auth.Login;
using AuthStarter.Application.Auth.Logout;
using AuthStarter.Application.Auth.Passkey.LoginComplete;
using AuthStarter.Application.Auth.Passkey.RegisterComplete;
using AuthStarter.Application.Auth.Passkey.RenamePasskey;
using AuthStarter.Application.Auth.RefreshToken;
using AuthStarter.Application.Auth.Register;
using AuthStarter.Application.Auth.ResendConfirmation;
using AuthStarter.Application.Auth.ResetPassword;
using AuthStarter.Application.Auth.TwoFactor.ConfirmEnrollment;
using AuthStarter.Application.Auth.TwoFactor.Disable;
using AuthStarter.Application.Auth.TwoFactor.RegenerateRecoveryCodes;
using AuthStarter.Application.Auth.TwoFactor.TwoFactorLogin;

namespace AuthStarter.Application.UnitTests.Auth;

/// <summary>各 Auth 用例的 FluentValidation 驗證器測試：界定每個欄位被接受／拒絕的條件。</summary>
public sealed class AuthValidatorTests
{
    private const string ValidEmail = "user@example.com";
    private const string ValidPassword = "correct-horse-battery-staple"; // >= 12 字元

    // ── Register ──────────────────────────────────────────────────────────
    [Fact]
    public void Register_ValidInput_Passes()
    {
        var result = new RegisterCommandValidator().Validate(new RegisterCommand(ValidEmail, ValidPassword));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", ValidPassword)]                 // email 空白
    [InlineData("not-an-email", ValidPassword)]     // email 格式錯誤
    [InlineData(ValidEmail, "")]                    // 密碼空白
    [InlineData(ValidEmail, "short")]               // 密碼 < 12 字元
    public void Register_InvalidInput_Fails(string email, string password)
    {
        var result = new RegisterCommandValidator().Validate(new RegisterCommand(email, password));
        Assert.False(result.IsValid);
    }

    // ── Login ─────────────────────────────────────────────────────────────
    [Fact]
    public void Login_ValidInput_Passes()
    {
        var result = new LoginCommandValidator().Validate(new LoginCommand(ValidEmail, "anything-nonempty"));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "pw")]               // email 空白
    [InlineData("not-an-email", "pw")]   // email 格式錯誤
    [InlineData(ValidEmail, "")]         // 密碼空白
    public void Login_InvalidInput_Fails(string email, string password)
    {
        var result = new LoginCommandValidator().Validate(new LoginCommand(email, password));
        Assert.False(result.IsValid);
    }

    // 登入<em>不</em>對密碼施加長度／複雜度規則（避免洩漏密碼政策、且既有密碼可能早於規則變更）。
    [Fact]
    public void Login_ShortPassword_StillPasses()
    {
        var result = new LoginCommandValidator().Validate(new LoginCommand(ValidEmail, "x"));
        Assert.True(result.IsValid);
    }

    // ── Refresh / Logout ────────────────────────────────────────────────────
    [Fact]
    public void Refresh_EmptyToken_Fails()
    {
        var result = new RefreshTokenCommandValidator().Validate(new RefreshTokenCommand(string.Empty));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Refresh_NonEmptyToken_Passes()
    {
        var result = new RefreshTokenCommandValidator().Validate(new RefreshTokenCommand("some-token"));
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Logout_EmptyToken_Fails()
    {
        var result = new LogoutCommandValidator().Validate(new LogoutCommand(string.Empty));
        Assert.False(result.IsValid);
    }

    // ── ConfirmEmail ────────────────────────────────────────────────────────
    [Fact]
    public void ConfirmEmail_ValidInput_Passes()
    {
        var result = new ConfirmEmailCommandValidator().Validate(new ConfirmEmailCommand(Guid.NewGuid(), "tok"));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(true, "tok")]    // userId 為 Guid.Empty
    [InlineData(false, "")]      // token 空白
    public void ConfirmEmail_InvalidInput_Fails(bool emptyUserId, string token)
    {
        var userId = emptyUserId ? Guid.Empty : Guid.NewGuid();
        var result = new ConfirmEmailCommandValidator().Validate(new ConfirmEmailCommand(userId, token));
        Assert.False(result.IsValid);
    }

    // ── ResendConfirmation / ForgotPassword（皆只驗 email）──────────────────────
    [Fact]
    public void ResendConfirmation_ValidEmail_Passes()
    {
        var result = new ResendConfirmationCommandValidator().Validate(new ResendConfirmationCommand(ValidEmail));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void ResendConfirmation_InvalidEmail_Fails(string email)
    {
        var result = new ResendConfirmationCommandValidator().Validate(new ResendConfirmationCommand(email));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void ForgotPassword_ValidEmail_Passes()
    {
        var result = new ForgotPasswordCommandValidator().Validate(new ForgotPasswordCommand(ValidEmail));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void ForgotPassword_InvalidEmail_Fails(string email)
    {
        var result = new ForgotPasswordCommandValidator().Validate(new ForgotPasswordCommand(email));
        Assert.False(result.IsValid);
    }

    // ── ResetPassword ─────────────────────────────────────────────────────────
    [Fact]
    public void ResetPassword_ValidInput_Passes()
    {
        var result = new ResetPasswordCommandValidator()
            .Validate(new ResetPasswordCommand(ValidEmail, "tok", ValidPassword));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "tok", ValidPassword)]            // email 空白
    [InlineData("not-an-email", "tok", ValidPassword)] // email 格式錯誤
    [InlineData(ValidEmail, "", ValidPassword)]        // token 空白
    [InlineData(ValidEmail, "tok", "short")]           // 新密碼 < 12 字元
    public void ResetPassword_InvalidInput_Fails(string email, string token, string newPassword)
    {
        var result = new ResetPasswordCommandValidator()
            .Validate(new ResetPasswordCommand(email, token, newPassword));
        Assert.False(result.IsValid);
    }

    // ── TwoFactor 管理（只驗 Code；UserId 來自權杖，不在此驗證）──────────────────
    [Fact]
    public void ConfirmTwoFactor_ValidCode_Passes()
    {
        var result = new ConfirmTwoFactorEnrollmentCommandValidator()
            .Validate(new ConfirmTwoFactorEnrollmentCommand(Guid.Empty, "123456"));
        Assert.True(result.IsValid); // UserId=Empty 不影響——刻意不驗 UserId
    }

    [Fact]
    public void ConfirmTwoFactor_EmptyCode_Fails()
    {
        var result = new ConfirmTwoFactorEnrollmentCommandValidator()
            .Validate(new ConfirmTwoFactorEnrollmentCommand(Guid.NewGuid(), ""));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void DisableTwoFactor_EmptyCode_Fails()
    {
        var result = new DisableTwoFactorCommandValidator()
            .Validate(new DisableTwoFactorCommand(Guid.NewGuid(), ""));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void RegenerateRecoveryCodes_EmptyCode_Fails()
    {
        var result = new RegenerateRecoveryCodesCommandValidator()
            .Validate(new RegenerateRecoveryCodesCommand(Guid.NewGuid(), ""));
        Assert.False(result.IsValid);
    }

    // ── TwoFactor 登入第二階段 ────────────────────────────────────────────────
    [Fact]
    public void TwoFactorLogin_ValidInput_Passes()
    {
        var result = new TwoFactorLoginCommandValidator()
            .Validate(new TwoFactorLoginCommand("mfa-token", "123456"));
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "123456")]      // MFA token 空白
    [InlineData("mfa-token", "")]   // code 空白
    public void TwoFactorLogin_InvalidInput_Fails(string mfaToken, string code)
    {
        var result = new TwoFactorLoginCommandValidator()
            .Validate(new TwoFactorLoginCommand(mfaToken, code));
        Assert.False(result.IsValid);
    }

    // ── Passkey ───────────────────────────────────────────────────────────────
    [Fact]
    public void PasskeyRegisterComplete_ValidInput_Passes()
    {
        var result = new CompletePasskeyRegistrationCommandValidator()
            .Validate(new CompletePasskeyRegistrationCommand(Guid.Empty, "{\"id\":\"x\"}", "my phone"));
        Assert.True(result.IsValid); // UserId=Empty 不影響——刻意不驗 UserId
    }

    [Fact]
    public void PasskeyRegisterComplete_EmptyCredential_Fails()
    {
        var result = new CompletePasskeyRegistrationCommandValidator()
            .Validate(new CompletePasskeyRegistrationCommand(Guid.NewGuid(), "", null));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void PasskeyLoginComplete_EmptyCredential_Fails()
    {
        var result = new CompletePasskeyLoginCommandValidator()
            .Validate(new CompletePasskeyLoginCommand(""));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void PasskeyRename_EmptyName_Fails()
    {
        var result = new RenamePasskeyCommandValidator()
            .Validate(new RenamePasskeyCommand(Guid.NewGuid(), "Y3JlZA", ""));
        Assert.False(result.IsValid);
    }
}
