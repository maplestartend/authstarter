using AuthStarter.Infrastructure.Crypto;
using AuthStarter.Infrastructure.Email;
using AuthStarter.Infrastructure.Persistence;
using AuthStarter.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AuthStarter.Infrastructure.IntegrationTests;

/// <summary>
/// 持久化寄信 outbox（M-outbox）對真實 PostgreSQL 的整合測試：
/// (1) 入列即落地且信件內文<strong>以 AES-GCM 密文靜態儲存</strong>（重設連結含 token，絕不明文落盤）；
/// (2) 背景 processor 取件、解密、交給 transport 後標記已送出；
/// (3) 失敗以指數退避重試、達上限後放棄（列保留供鑑識）；重試前的列不會被重複取件；
/// (4) 已送出／已放棄的列依保留期清除。
/// 多 replica 的 SKIP LOCKED 併發取件無法決定性重現，於 processor 的 claim SQL 註解記載。
/// </summary>
public sealed class EmailOutboxTests(PostgresFixture fixture) : IAsyncLifetime
{
    private sealed class RecordingTransport : IEmailTransport
    {
        public List<EmailMessage> Sent { get; } = [];

        public bool Fail { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("smtp down");
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private static readonly IConfiguration CryptoConfig = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Crypto:AllowEphemeralDevelopmentKeys"] = "true" })
        .Build();

    private static readonly DateTimeOffset Start = new(2026, 7, 20, 12, 0, 0, TimeSpan.Zero);

    private readonly TestClock _clock = new(Start);
    private readonly RecordingTransport _transport = new();
    private ServiceProvider? _provider;

    private ServiceProvider Provider => _provider ??= BuildProvider();

    public async ValueTask InitializeAsync() => await fixture.ResetAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(fixture.DataSource, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .AddInterceptors(new AuditSaveChangesInterceptor(_clock)));
        services.AddCrypto(CryptoConfig);
        services.AddSingleton<IEmailTransport>(_transport);
        services.AddSingleton<EmailOutboxSignal>();
        services.AddSingleton<IEmailOutbox, EmailOutbox>();
        services.AddScoped<EmailOutboxProcessor>();
        return services.BuildServiceProvider();
    }

    private async Task<int> ProcessAsync()
    {
        await using var scope = Provider.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>();
        return await processor.ProcessDueAsync(TestContext.Current.CancellationToken);
    }

    private async Task<EmailOutboxMessage> SingleRowAsync()
    {
        await using var scope = Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.EmailOutbox.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    }

    private Task EnqueueAsync(string html = "<p>secret-link</p>", string text = "secret-link") =>
        Provider.GetRequiredService<IEmailOutbox>().EnqueueAsync(
            new EmailMessage("user@example.com", "subject", html, text),
            "email-confirmation",
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task Enqueue_stores_bodies_encrypted_and_processor_delivers_the_plaintext()
    {
        await EnqueueAsync();

        // 靜態落地必須是密文：確認連結（含 token）絕不明文躺在資料庫裡。
        var row = await SingleRowAsync();
        Assert.Null(row.SentAt);
        Assert.True(row.HtmlBody.ToCipher().AsSpan().IndexOf("secret-link"u8) < 0);
        Assert.True(row.TextBody.ToCipher().AsSpan().IndexOf("secret-link"u8) < 0);

        var claimed = await ProcessAsync();

        Assert.Equal(1, claimed);
        var sent = Assert.Single(_transport.Sent);
        Assert.Equal("<p>secret-link</p>", sent.HtmlBody);
        Assert.Equal("secret-link", sent.TextBody);
        Assert.Equal("user@example.com", sent.ToEmail);
        Assert.NotNull((await SingleRowAsync()).SentAt);
    }

    [Fact]
    public async Task Failed_send_retries_with_backoff_and_eventually_gives_up()
    {
        _transport.Fail = true;
        await EnqueueAsync();

        for (var attempt = 1; attempt <= EmailOutboxProcessor.MaxAttempts; attempt++)
        {
            Assert.Equal(1, await ProcessAsync());

            var row = await SingleRowAsync();
            Assert.Equal(attempt, row.AttemptCount);
            Assert.Null(row.SentAt);
            Assert.NotNull(row.LastError);
            Assert.True(row.NextAttemptAt > _clock.UtcNow); // 退避：下次嘗試在未來

            // 退避時間未到前不得重複取件（也涵蓋「claim 租約」的單機語意）。
            Assert.Equal(0, await ProcessAsync());

            _clock.UtcNow = row.NextAttemptAt.AddSeconds(1);
        }

        // 達到嘗試上限後放棄：不再取件，列保留供鑑識。
        Assert.Equal(0, await ProcessAsync());
        Assert.Equal(EmailOutboxProcessor.MaxAttempts, (await SingleRowAsync()).AttemptCount);
    }

    [Fact]
    public async Task Sent_rows_are_purged_after_the_sent_retention_window()
    {
        await EnqueueAsync();
        Assert.Equal(1, await ProcessAsync()); // 送出成功 → SentAt = now

        // 過了已送出保留期後的下一個處理循環把列清掉。
        _clock.UtcNow = Start + EmailOutboxProcessor.SentRetention + TimeSpan.FromMinutes(1);
        Assert.Equal(0, await ProcessAsync());

        await using var scope = Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(0, await context.EmailOutbox.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Given_up_rows_survive_until_the_failed_retention_window_then_are_purged()
    {
        _transport.Fail = true;
        await EnqueueAsync();

        // 耗盡全部嘗試 → 放棄（SentAt 仍為 null、AttemptCount = Max）。
        for (var attempt = 1; attempt <= EmailOutboxProcessor.MaxAttempts; attempt++)
        {
            await ProcessAsync();
            _clock.UtcNow = (await SingleRowAsync()).NextAttemptAt.AddSeconds(1);
        }

        // 安全邊界：仍在 Failed 保留期內的循環不得刪掉「未送出」的放棄列（護 purge 述詞的回歸）。
        Assert.Equal(1, await CountRowsAsync());

        // 過了 Failed 保留期才清除。
        _clock.UtcNow += EmailOutboxProcessor.FailedRetention;
        await ProcessAsync();
        Assert.Equal(0, await CountRowsAsync());
    }

    [Fact]
    public async Task Ciphertext_moved_to_another_row_fails_to_decrypt_and_is_not_delivered()
    {
        // 受害者的信入列並送出（留下含 token 的密文在 DB 裡）。
        await Provider.GetRequiredService<IEmailOutbox>().EnqueueAsync(
            new EmailMessage("victim@example.com", "reset", "<p>victim-token</p>", "victim-token"),
            "password-reset", TestContext.Current.CancellationToken);
        Assert.Equal(1, await ProcessAsync());

        // 攻擊者（有 DB 寫入權、無金鑰）把受害者的密文搬到一列 ToEmail 指向自己、且未送出的新列。
        // AAD 綁列身分（Id）→ 用攻擊列的 Id 解密受害列的密文必定失敗，token 不會被騙寄出去。
        await using (var scope = Provider.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var victim = await context.EmailOutbox.SingleAsync(TestContext.Current.CancellationToken);
            context.EmailOutbox.Add(new EmailOutboxMessage
            {
                Id = Guid.CreateVersion7(),
                ToEmail = "attacker@example.com",
                Subject = "reset",
                HtmlBody = victim.HtmlBody, // 竊來的密文
                TextBody = victim.TextBody,
                Purpose = "password-reset",
                CreatedAt = _clock.UtcNow,
                NextAttemptAt = _clock.UtcNow,
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // 唯一待送的是攻擊列（受害列已送出、SentAt 非 null 不再取件）→ 解密失敗走退避，絕不寄達。
        await ProcessAsync();

        Assert.DoesNotContain(_transport.Sent, message => message.ToEmail == "attacker@example.com");
        await using var verify = Provider.CreateAsyncScope();
        var db = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        var attackerRow = await db.EmailOutbox
            .SingleAsync(row => row.ToEmail == "attacker@example.com", TestContext.Current.CancellationToken);
        Assert.Null(attackerRow.SentAt);
        Assert.NotNull(attackerRow.LastError);
    }

    private async Task<int> CountRowsAsync()
    {
        await using var scope = Provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.EmailOutbox.CountAsync(TestContext.Current.CancellationToken);
    }
}
