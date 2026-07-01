using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AuthStarter.Api.IntegrationTests;

/// <summary>
/// 測試用的最小 FIDO2/WebAuthn 虛擬驗證器（ES256 / P-256）。產生密碼學上有效、簽過 challenge 的 credential JSON，
/// 讓整合測試能對真實的 ASP.NET Core Identity <c>PerformPasskeyAttestation/AssertionAsync</c> 跑完整的
/// 註冊→登入 round-trip。attestation 採 <c>fmt:"none"</c>（Identity 預設不驗 attestation statement）。
/// </summary>
internal sealed class VirtualAuthenticator
{
    private const string Origin = "http://localhost"; // 對應 TestServer 的預設 base address

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private byte[] _credentialId = [];
    private byte[] _userHandle = [];
    private string _rpId = "localhost";

    /// <summary>已註冊 passkey 的 credentialId（base64url）。供後續斷言/管理使用。</summary>
    public string CredentialIdBase64Url => Base64Url.EncodeToString(_credentialId);

    /// <summary>
    /// 依伺服器回傳的 creation options（PublicKeyCredentialCreationOptions JSON）產生 attestation credential JSON。
    /// 產生新的 P-256 金鑰對與 credentialId，並把公鑰（COSE EC2）包進 authenticatorData。
    /// </summary>
    public string CreateAttestation(string creationOptionsJson)
    {
        using var doc = JsonDocument.Parse(creationOptionsJson);
        var root = doc.RootElement;

        _rpId = root.GetProperty("rp").GetProperty("id").GetString()!;
        var challenge = root.GetProperty("challenge").GetString()!;
        _userHandle = Base64Url.DecodeFromChars(root.GetProperty("user").GetProperty("id").GetString());
        _credentialId = RandomNumberGenerator.GetBytes(32);

        var clientDataJson = BuildClientDataJson("webauthn.create", challenge);

        // authData = rpIdHash(32) | flags(1) | signCount(4) | attestedCredentialData
        var authData = BuildAuthenticatorData(
            includeAttestedCredentialData: true, signCount: 0);

        var attestationObject = EncodeAttestationObject(authData);

        return BuildCredentialJson(new Dictionary<string, string>
        {
            ["clientDataJSON"] = Base64Url.EncodeToString(clientDataJson),
            ["attestationObject"] = Base64Url.EncodeToString(attestationObject),
        });
    }

    /// <summary>
    /// 依伺服器回傳的 request options（PublicKeyCredentialRequestOptions JSON）產生 assertion credential JSON：
    /// 以註冊時的私鑰簽 <c>authenticatorData || SHA256(clientDataJSON)</c>（ES256，DER 編碼簽章）。
    /// </summary>
    public string CreateAssertion(string requestOptionsJson)
    {
        using var doc = JsonDocument.Parse(requestOptionsJson);
        var root = doc.RootElement;

        if (root.TryGetProperty("rpId", out var rpIdElement) && rpIdElement.ValueKind == JsonValueKind.String)
        {
            _rpId = rpIdElement.GetString()!;
        }

        var challenge = root.GetProperty("challenge").GetString()!;
        var clientDataJson = BuildClientDataJson("webauthn.get", challenge);
        var authenticatorData = BuildAuthenticatorData(includeAttestedCredentialData: false, signCount: 1);

        var clientDataHash = SHA256.HashData(clientDataJson);
        var signedPayload = new byte[authenticatorData.Length + clientDataHash.Length];
        authenticatorData.CopyTo(signedPayload, 0);
        clientDataHash.CopyTo(signedPayload, authenticatorData.Length);

        // WebAuthn 的 ES256 簽章為 ASN.1 DER 序列（非 raw r||s）。
        var signature = _key.SignData(signedPayload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        return BuildCredentialJson(new Dictionary<string, string>
        {
            ["clientDataJSON"] = Base64Url.EncodeToString(clientDataJson),
            ["authenticatorData"] = Base64Url.EncodeToString(authenticatorData),
            ["signature"] = Base64Url.EncodeToString(signature),
            ["userHandle"] = Base64Url.EncodeToString(_userHandle),
        });
    }

    private static byte[] BuildClientDataJson(string type, string challenge)
    {
        // 欄位順序與 WebAuthn 客戶端慣例一致；challenge 直接沿用伺服器送來的 base64url 字串。
        var json = $"{{\"type\":\"{type}\",\"challenge\":\"{challenge}\",\"origin\":\"{Origin}\",\"crossOrigin\":false}}";
        return Encoding.UTF8.GetBytes(json);
    }

    private byte[] BuildAuthenticatorData(bool includeAttestedCredentialData, uint signCount)
    {
        var rpIdHash = SHA256.HashData(Encoding.UTF8.GetBytes(_rpId));

        // flags：UP(0x01) | UV(0x04)；attestation 另含 AT(0x40)。
        byte flags = 0x01 | 0x04;
        if (includeAttestedCredentialData)
        {
            flags |= 0x40;
        }

        using var stream = new MemoryStream();
        stream.Write(rpIdHash);
        stream.WriteByte(flags);

        Span<byte> counter = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(counter, signCount);
        stream.Write(counter);

        if (includeAttestedCredentialData)
        {
            stream.Write(new byte[16]); // AAGUID：全 0（none attestation）
            Span<byte> credIdLen = stackalloc byte[2];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(credIdLen, (ushort)_credentialId.Length);
            stream.Write(credIdLen);
            stream.Write(_credentialId);
            stream.Write(EncodeCosePublicKey());
        }

        return stream.ToArray();
    }

    private byte[] EncodeCosePublicKey()
    {
        var parameters = _key.ExportParameters(includePrivateParameters: false);

        var writer = new CborWriter();
        writer.WriteStartMap(5);
        writer.WriteInt32(1); // kty
        writer.WriteInt32(2); // EC2
        writer.WriteInt32(3); // alg
        writer.WriteInt32(-7); // ES256
        writer.WriteInt32(-1); // crv
        writer.WriteInt32(1); // P-256
        writer.WriteInt32(-2); // x
        writer.WriteByteString(parameters.Q.X!);
        writer.WriteInt32(-3); // y
        writer.WriteByteString(parameters.Q.Y!);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] EncodeAttestationObject(byte[] authData)
    {
        var writer = new CborWriter();
        writer.WriteStartMap(3);
        writer.WriteTextString("fmt");
        writer.WriteTextString("none");
        writer.WriteTextString("attStmt");
        writer.WriteStartMap(0);
        writer.WriteEndMap();
        writer.WriteTextString("authData");
        writer.WriteByteString(authData);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private string BuildCredentialJson(Dictionary<string, string> response)
    {
        var id = Base64Url.EncodeToString(_credentialId);
        var responseJson = string.Join(",", response.Select(kv => $"\"{kv.Key}\":\"{kv.Value}\""));
        return $"{{\"id\":\"{id}\",\"rawId\":\"{id}\",\"type\":\"public-key\","
            + $"\"response\":{{{responseJson}}},"
            + "\"clientExtensionResults\":{},\"authenticatorAttachment\":\"platform\"}";
    }
}
