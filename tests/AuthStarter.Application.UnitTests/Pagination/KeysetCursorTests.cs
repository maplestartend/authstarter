using AuthStarter.Application.Common.Pagination;

namespace AuthStarter.Application.UnitTests.Pagination;

/// <summary>
/// KeysetCursor 編解碼的測試：round-trip 保真（建立時間 + id 的複合鍵）、不透明且 URL-safe，以及格式不正確時
/// 一律安全回 <c>false</c>（不擲例外、不被悄悄忽略），由呼叫端轉成驗證錯誤。
/// </summary>
public sealed class KeysetCursorTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 6, 30, 8, 15, 42, TimeSpan.Zero);
    private static readonly Guid Id = Guid.Parse("0190a000-0000-7000-8000-000000000001");

    [Fact]
    public void Encode_then_TryDecode_round_trips()
    {
        var encoded = new KeysetCursor(CreatedAt, Id).Encode();

        var ok = KeysetCursor.TryDecode(encoded, out var decoded);

        Assert.True(ok);
        Assert.Equal(CreatedAt.UtcTicks, decoded.CreatedAt.UtcTicks);
        Assert.Equal(Id, decoded.Id);
    }

    [Fact]
    public void Encode_is_url_safe_and_opaque()
    {
        var encoded = new KeysetCursor(CreatedAt, Id).Encode();

        // base64url：不含 '+'、'/'、'='，可安全放進查詢字串。
        Assert.DoesNotContain('+', encoded);
        Assert.DoesNotContain('/', encoded);
        Assert.DoesNotContain('=', encoded);
        // 不透明：不直接外露 id 字面。
        Assert.DoesNotContain(Id.ToString(), encoded, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("!!!not-base64url!!!")]
    [InlineData("bm8tc2VwYXJhdG9y")] // base64url of "no-separator"（無冒號分隔）
    public void TryDecode_invalid_input_returns_false(string cursor)
    {
        var ok = KeysetCursor.TryDecode(cursor, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryDecode_nonNumeric_ticks_returns_false()
    {
        // base64url of "abc:0190a000-0000-7000-8000-000000000001"（ticks 非數字）
        var bad = System.Buffers.Text.Base64Url.EncodeToString(
            System.Text.Encoding.UTF8.GetBytes($"abc:{Id:D}"));

        var ok = KeysetCursor.TryDecode(bad, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryDecode_invalid_guid_returns_false()
    {
        var bad = System.Buffers.Text.Base64Url.EncodeToString(
            System.Text.Encoding.UTF8.GetBytes($"{CreatedAt.UtcTicks}:not-a-guid"));

        var ok = KeysetCursor.TryDecode(bad, out _);

        Assert.False(ok);
    }
}
