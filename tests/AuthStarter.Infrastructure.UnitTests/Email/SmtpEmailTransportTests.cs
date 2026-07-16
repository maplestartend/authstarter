using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AuthStarter.Infrastructure.Email;
using Microsoft.Extensions.Options;

namespace AuthStarter.Infrastructure.UnitTests.Email;

/// <summary>
/// SmtpEmailTransport 的測試：驗證 <see cref="SmtpOptions.TimeoutSeconds"/> 真的套用到 MailKit 的
/// 每步網路操作逾時（此處覆蓋「第一步讀取永無回應」的黑洞路徑）。情境對應真實故障：主機商把出站
/// SMTP 黑洞（TCP 能握手、但對方永不回應）時，寄信必須在設定的逾時內失敗，而不是掛滿 MailKit
/// 預設的約 120 秒拖垮呼叫端請求。
/// </summary>
public sealed class SmtpEmailTransportTests
{
    [Fact]
    public async Task SendAsync_ServerAcceptsButNeverGreets_FailsWithinConfiguredTimeout()
    {
        // 只 Start、不 Accept：OS 會完成 TCP 握手（backlog），但永遠沒有 SMTP greeting——
        // 模擬「連得上卻等不到回應」的黑洞行為。
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var transport = new SmtpEmailTransport(Options.Create(new EmailOptions
        {
            FromAddress = "no-reply@test.local",
            Smtp = new SmtpOptions
            {
                Host = "127.0.0.1",
                Port = port,
                UseStartTls = false,
                TimeoutSeconds = 1,
            },
        }));
        var message = new EmailMessage("user@example.com", "subject", "<p>hi</p>", "hi");

        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<Exception>(
            () => transport.SendAsync(message, TestContext.Current.CancellationToken));
        stopwatch.Stop();

        // 上限取得寬鬆（30s ≫ 1s）以免慢機器誤判；重點是遠小於 MailKit 預設的 ~120s。
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(30),
            $"SendAsync took {stopwatch.Elapsed} — TimeoutSeconds was not applied.");
    }
}
