using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace AuthStarter.Application.Common.Pagination;

/// <summary>
/// keyset（seek）分頁的游標：以「建立時間 + id」這組具決定性、唯一且穩定的複合排序鍵定位上一頁的最後一筆，
/// 讓下一頁以 <c>WHERE (CreatedAt, Id) &lt; cursor</c> 取得——相較 OFFSET 分頁，深頁不會線性變慢、且插入新列不會
/// 造成跳頁／重複。對外是不透明的 base64url 字串（用戶端不應解讀其內容）。<see cref="CreatedAt"/> 以 UTC ticks 編碼。
/// </summary>
/// <param name="CreatedAt">上一頁最後一筆的建立時間（UTC）。</param>
/// <param name="Id">上一頁最後一筆的 id（同建立時間時的決勝鍵，保證全序）。</param>
public sealed record KeysetCursor(DateTimeOffset CreatedAt, Guid Id)
{
    /// <summary>編碼為不透明的 base64url 游標字串。</summary>
    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{CreatedAt.UtcTicks.ToString(CultureInfo.InvariantCulture)}:{Id:D}"));

    /// <summary>
    /// 解碼不透明游標字串。格式不正確（非 base64url、缺欄位、ticks／Guid 無法解析）一律回 <c>false</c>，
    /// 由呼叫端轉成驗證錯誤（不讓壞游標變成例外或被悄悄忽略）。
    /// </summary>
    public static bool TryDecode(string cursor, out KeysetCursor result)
    {
        result = default!;
        if (string.IsNullOrEmpty(cursor))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
        }
        catch (FormatException)
        {
            return false;
        }

        var separator = decoded.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || separator == decoded.Length - 1)
        {
            return false;
        }

        if (!long.TryParse(decoded.AsSpan(0, separator), CultureInfo.InvariantCulture, out var ticks)
            || ticks < 0 || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(decoded[(separator + 1)..], "D", out var id))
        {
            return false;
        }

        result = new KeysetCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
        return true;
    }
}

/// <summary>一頁 keyset 分頁結果：本頁項目，以及取得下一頁所需的不透明游標（沒有下一頁時為 <c>null</c>）。</summary>
/// <param name="Items">本頁的項目（依排序鍵遞減）。</param>
/// <param name="NextCursor">下一頁的游標；<c>null</c> 表示已是最後一頁。</param>
public sealed record KeysetPage<T>(IReadOnlyList<T> Items, string? NextCursor);
