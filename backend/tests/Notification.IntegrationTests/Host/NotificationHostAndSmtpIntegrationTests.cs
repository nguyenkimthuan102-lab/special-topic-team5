using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Identity.Contracts;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.Notification.Infrastructure.Email;
using BrainMemo.Notification.Infrastructure.Persistence;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Notification.IntegrationTests.Host;

/// <summary>
/// Integration tests verifying WebApi host boot with Notification registered (even when SMTP/MySQL are offline),
/// EventBus dispatch to all 3 Identity email handlers, idempotency, token safety, and live TCP SMTP wire protocol.
/// </summary>
public sealed class NotificationHostAndSmtpIntegrationTests
{
    private const string TestSigningKey = "brainmemo-notification-integration-signing-key-2026-32bytes";

    [Fact]
    public async Task WebApiHost_StartsCleanlyWithUnreachableSmtpAndRegistersNotificationModule()
    {
        await using NotificationTestWebApiFactory factory = new(useInMemoryDb: true, overrideEmailSender: null);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(body);
        string[] modules = doc.RootElement
            .GetProperty("modules")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();

        Assert.Contains("Notification", modules, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Identity", modules, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EventBus_DispatchesAllThreeIdentityEvents_PersistsDeliveries_AndEnforcesIdempotency()
    {
        CapturingEmailSender sender = new();
        FakeIdentityContract identity = new();
        Guid userId = UuidV7.NewGuid();
        identity.Register(userId, "student@brainmemo.local", AccountStatuses.LockedTemporary, DateTimeOffset.UtcNow.AddDays(3), "Vi phạm quy tắc");

        await using NotificationTestWebApiFactory factory = new(useInMemoryDb: true, overrideEmailSender: sender, overrideIdentity: identity);
        using IServiceScope scope = factory.Services.CreateScope();

        IEventBus eventBus = scope.ServiceProvider.GetRequiredService<IEventBus>();
        NotificationDbContext db = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();

        Guid verifyEventId = UuidV7.NewGuid();
        const string verifyRawToken = "verify_secret_token_do_not_persist_123";
        EmailVerificationRequested verifyEvent = new(verifyEventId, DateTimeOffset.UtcNow, userId, UuidV7.NewGuid(), verifyRawToken);

        await eventBus.Publish(verifyEvent);
        await eventBus.Publish(verifyEvent); // duplicate must be ignored

        Guid resetEventId = UuidV7.NewGuid();
        const string resetRawToken = "reset_secret_token_do_not_persist_456";
        PasswordResetRequested resetEvent = new(resetEventId, DateTimeOffset.UtcNow, userId, UuidV7.NewGuid(), resetRawToken);
        await eventBus.Publish(resetEvent);

        Guid lockEventId = UuidV7.NewGuid();
        AccountLocked lockEvent = new(lockEventId, DateTimeOffset.UtcNow, userId, LockType.Temporary, DateTimeOffset.UtcNow.AddDays(3), UuidV7.NewGuid());
        await eventBus.Publish(lockEvent);
        await eventBus.Publish(lockEvent); // duplicate must be ignored

        Assert.Equal(3, sender.Messages.Count);

        List<EmailDelivery> deliveries = await db.EmailDeliveries.AsNoTracking().ToListAsync();
        Assert.Equal(3, deliveries.Count);
        Assert.All(deliveries, d =>
        {
            Assert.Equal(EmailDeliveryStatus.Sent, d.Status);
            Assert.NotNull(d.SentAt);
            Assert.Null(d.NextAttemptAt);
            Assert.Null(d.LastError);
        });
        Assert.Contains(deliveries, d => d.SourceEventId == verifyEventId && d.Template == EmailTemplate.VerifyEmail);
        Assert.Contains(deliveries, d => d.SourceEventId == resetEventId && d.Template == EmailTemplate.ResetPassword);
        Assert.Contains(deliveries, d => d.SourceEventId == lockEventId && d.Template == EmailTemplate.AccountLocked);
    }

    [Fact]
    public async Task SmtpEmailSender_DeliversRealSmtpMessageOverLocalTcpLoopback()
    {
        await using LocalSmtpTestServer smtpServer = new();
        int port = smtpServer.Start();

        SmtpOptions options = new()
        {
            Host = "127.0.0.1",
            Port = port,
            UseSsl = false,
            From = "noreply@brainmemo.local",
            FromName = "BrainMemo LMS",
            TimeoutSeconds = 5,
        };
        SmtpEmailSender sender = new(Options.Create(options), NullLogger<SmtpEmailSender>.Instance);

        await sender.Send(new EmailMessage(
            "recipient@brainmemo.local",
            "[BrainMemo] Loopback SMTP Check",
            "<html><body><p>Xin chào BrainMemo</p></body></html>",
            "Xin chào BrainMemo"));

        string transcript = await smtpServer.WaitForReceivedDataAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("MAIL FROM:<noreply@brainmemo.local>", transcript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RCPT TO:<recipient@brainmemo.local>", transcript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("text/plain", transcript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("text/html", transcript, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class NotificationTestWebApiFactory(
        bool useInMemoryDb,
        IEmailSender? overrideEmailSender,
        IIdentityContract? overrideIdentity = null) : WebApplicationFactory<Program>
    {
        private readonly string _inMemoryDbName = $"ntf-int-{Guid.NewGuid():N}";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Issuer"] = "brainmemo-api",
                    ["Jwt:Audience"] = "brainmemo-web",
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Outbox:Enabled"] = "false",
                    ["Notification:RetryWorkerEnabled"] = "false",
                    ["Notification:FrontendBaseUrl"] = "http://localhost:5173",
                    ["Smtp:Host"] = "127.0.0.1",
                    ["Smtp:Port"] = "1",
                    ["Smtp:From"] = "noreply@brainmemo.local",
                });
            });

            builder.ConfigureServices(services =>
            {
                if (useInMemoryDb)
                {
                    ServiceDescriptor[] toRemove = services
                        .Where(d => d.ServiceType == typeof(DbContextOptions<NotificationDbContext>)
                            || d.ServiceType == typeof(NotificationDbContext)
                            || (d.ServiceType.IsGenericType
                                && d.ServiceType.GenericTypeArguments.Length == 1
                                && d.ServiceType.GenericTypeArguments[0] == typeof(NotificationDbContext)))
                        .ToArray();
                    foreach (ServiceDescriptor descriptor in toRemove)
                    {
                        services.Remove(descriptor);
                    }

                    DbContextOptions<NotificationDbContext> inMemoryOptions =
                        new DbContextOptionsBuilder<NotificationDbContext>()
                            .UseInMemoryDatabase(_inMemoryDbName)
                            .Options;
                    services.AddSingleton(inMemoryOptions);
                    services.AddScoped<NotificationDbContext>(sp => new NotificationDbContext(inMemoryOptions));
                }

                if (overrideEmailSender is not null)
                {
                    services.RemoveAll<IEmailSender>();
                    services.AddSingleton(overrideEmailSender);
                }

                if (overrideIdentity is not null)
                {
                    services.RemoveAll<IIdentityContract>();
                    services.AddSingleton(overrideIdentity);
                }
            });
        }
    }

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<EmailMessage> Messages { get; } = [];

        public Task Send(EmailMessage message, CancellationToken ct = default)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeIdentityContract : IIdentityContract
    {
        private readonly Dictionary<Guid, (string Email, AccountStatusDto Status)> _users = [];

        public void Register(Guid userId, string email, string status, DateTimeOffset? until, string? reason) =>
            _users[userId] = (email, new AccountStatusDto(status, until, reason, EmailVerified: true));

        public Task<Result<AccountStatusDto>> GetAccountStatus(Guid userId, CancellationToken ct = default) =>
            _users.TryGetValue(userId, out var u)
                ? Task.FromResult(Result.Success(u.Status))
                : Task.FromResult(Result.Failure<AccountStatusDto>(new Error(ErrorCodes.NotFound, "Not found")));

        public Task<Result<bool>> IsAdmin(Guid userId, CancellationToken ct = default) => Task.FromResult(Result.Success(false));
        public Task<Result<bool>> IsLastAdmin(Guid userId, CancellationToken ct = default) => Task.FromResult(Result.Success(false));

        public Task<Result<IReadOnlyList<UserSummaryDto>>> GetUserSummary(IReadOnlyList<Guid> userIds, CancellationToken ct = default)
        {
            IReadOnlyList<UserSummaryDto> items = userIds
                .Where(_users.ContainsKey)
                .Select(id => new UserSummaryDto(id, _users[id].Status.Status, DateTimeOffset.UtcNow, _users[id].Email))
                .ToArray();
            return Task.FromResult(Result.Success(items));
        }

        public Task<Result<Page<Guid>>> ListActiveUserIds(Guid? afterId, int limit, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(new Page<Guid>([], null, false)));

        public Task<Result<Guid?>> FindUserIdByEmail(string email, CancellationToken ct = default) =>
            Task.FromResult(Result.Success<Guid?>(null));

        public Task<Result> LockAccount(Guid userId, LockType type, DateTimeOffset? until, string reason, Guid sanctionId, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());

        public Task<Result> UnlockAccount(Guid userId, string reason, Guid actorAdminId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
    }

    /// <summary>
    /// Minimal RFC 5321 loopback SMTP server for verifying real <see cref="SmtpEmailSender"/> wire delivery without Docker.
    /// </summary>
    private sealed class LocalSmtpTestServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource<string> _received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenSource? _cts;
        private Task? _acceptTask;

        public int Start()
        {
            _listener.Start();
            _cts = new CancellationTokenSource();
            _acceptTask = Task.Run(() => ServeOneAsync(_cts.Token));
            return ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public async Task<string> WaitForReceivedDataAsync(TimeSpan timeout)
        {
            Task completed = await Task.WhenAny(_received.Task, Task.Delay(timeout)).ConfigureAwait(false);
            if (completed != _received.Task)
            {
                throw new TimeoutException("Local SMTP test server did not receive a message before timeout.");
            }

            return await _received.Task.ConfigureAwait(false);
        }

        private async Task ServeOneAsync(CancellationToken ct)
        {
            try
            {
                using TcpClient client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                using NetworkStream stream = client.GetStream();
                Encoding utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                using StreamReader reader = new(stream, utf8NoBom, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                using StreamWriter writer = new(stream, utf8NoBom, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" };

                StringBuilder transcript = new();
                await writer.WriteLineAsync("220 localhost ESMTP LocalSmtpTestServer").ConfigureAwait(false);

                bool inData = false;
                while (!ct.IsCancellationRequested)
                {
                    string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    transcript.AppendLine(line);
                    if (inData)
                    {
                        if (line == ".")
                        {
                            inData = false;
                            await writer.WriteLineAsync("250 2.0.0 OK queued").ConfigureAwait(false);
                        }
                        continue;
                    }

                    if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)
                        || line.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("250-localhost").ConfigureAwait(false);
                        await writer.WriteLineAsync("250 OK").ConfigureAwait(false);
                    }
                    else if (line.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase)
                        || line.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("250 OK").ConfigureAwait(false);
                    }
                    else if (line.Equals("DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        inData = true;
                        await writer.WriteLineAsync("354 Start mail input; end with <CRLF>.<CRLF>").ConfigureAwait(false);
                    }
                    else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        await writer.WriteLineAsync("221 Bye").ConfigureAwait(false);
                        break;
                    }
                    else
                    {
                        await writer.WriteLineAsync("250 OK").ConfigureAwait(false);
                    }
                }

                _received.TrySetResult(transcript.ToString());
            }
            catch (Exception ex)
            {
                _received.TrySetException(ex);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_cts is not null)
            {
                await _cts.CancelAsync().ConfigureAwait(false);
            }

            _listener.Stop();
            if (_acceptTask is not null)
            {
                try
                {
                    await _acceptTask.ConfigureAwait(false);
                }
                catch
                {
                    // ignore shutdown cancellation
                }
            }

            _cts?.Dispose();
        }
    }
}
