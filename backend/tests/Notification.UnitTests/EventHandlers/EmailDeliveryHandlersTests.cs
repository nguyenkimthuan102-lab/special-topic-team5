using System.Net.Mail;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Identity.Contracts;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Application.EventHandlers;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.SharedKernel.Pagination;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Notification.UnitTests.EventHandlers;

public sealed class EmailDeliveryHandlersTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EmailVerificationRequested_ValidEvent_SendsEmailAndMarksSentWithoutStoringToken()
    {
        TestHarness harness = new();
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        const string rawToken = "SUPER_SECRET_VERIFY_TOKEN_987654321";
        harness.Identity.RegisterUser(userId, "alice@brainmemo.local");

        await harness.VerifyHandler.HandleAsync(
            new EmailVerificationRequested(eventId, FixedNow, userId, UuidV7.NewGuid(), rawToken));

        EmailMessage sent = Assert.Single(harness.EmailSender.SentMessages);
        Assert.Equal("alice@brainmemo.local", sent.ToEmail);
        Assert.Contains(rawToken, sent.HtmlBody, StringComparison.Ordinal);

        EmailDelivery persisted = Assert.Single(harness.Repository.Items);
        Assert.Equal(eventId, persisted.SourceEventId);
        Assert.Equal(EmailTemplate.VerifyEmail, persisted.Template);
        Assert.Equal(EmailDeliveryStatus.Sent, persisted.Status);
        Assert.Equal(1, persisted.AttemptCount);
        Assert.Equal(FixedNow, persisted.SentAt);
        Assert.Null(persisted.NextAttemptAt);
        Assert.Null(persisted.LastError);

        Assert.All(harness.Logger.Entries, entry =>
            Assert.DoesNotContain(rawToken, entry, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PasswordResetRequested_TransientSmtpError_RetriesUpToLimitAndRedactsTokenFromDbAndLogs()
    {
        TestHarness harness = new(inMemoryMaxAttempts: 3, inMemoryBaseDelayMs: 50);
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        const string rawToken = "RAW_RESET_SECRET_XYZ_999";
        harness.Identity.RegisterUser(userId, "bob@brainmemo.local");
        harness.EmailSender.OnSend = _ =>
            throw new SmtpException(SmtpStatusCode.ServiceNotAvailable, $"Temp failure for link ?token={rawToken}");

        await harness.ResetHandler.HandleAsync(
            new PasswordResetRequested(eventId, FixedNow, userId, UuidV7.NewGuid(), rawToken));

        Assert.Equal(3, harness.EmailSender.AttemptCount);
        Assert.Equal(2, harness.RetryDelay.RecordedDelays.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(50), harness.RetryDelay.RecordedDelays[0]);
        Assert.Equal(TimeSpan.FromMilliseconds(100), harness.RetryDelay.RecordedDelays[1]);

        EmailDelivery persisted = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailTemplate.ResetPassword, persisted.Template);
        Assert.Equal(EmailDeliveryStatus.Failed, persisted.Status);
        Assert.Equal(3, persisted.AttemptCount);
        Assert.Null(persisted.NextAttemptAt);
        Assert.Null(persisted.SentAt);
        Assert.NotNull(persisted.LastError);
        Assert.DoesNotContain(rawToken, persisted.LastError, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", persisted.LastError, StringComparison.Ordinal);

        Assert.NotEmpty(harness.Logger.Entries);
        Assert.All(harness.Logger.Entries, entry =>
            Assert.DoesNotContain(rawToken, entry, StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmailVerificationRequested_TransientErrorThenSuccess_SucceedsOnSecondAttempt()
    {
        TestHarness harness = new(inMemoryMaxAttempts: 3, inMemoryBaseDelayMs: 10);
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        harness.Identity.RegisterUser(userId, "charlie@brainmemo.local");
        harness.EmailSender.OnSend = attempt =>
        {
            if (attempt == 1)
            {
                throw new TimeoutException("SMTP timeout");
            }
        };

        await harness.VerifyHandler.HandleAsync(
            new EmailVerificationRequested(eventId, FixedNow, userId, UuidV7.NewGuid(), "tok_ok_123"));

        Assert.Equal(2, harness.EmailSender.AttemptCount);
        Assert.Single(harness.EmailSender.SentMessages);
        EmailDelivery persisted = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailDeliveryStatus.Sent, persisted.Status);
        Assert.Equal(2, persisted.AttemptCount);
        Assert.NotNull(persisted.SentAt);
    }

    [Fact]
    public async Task EmailVerificationRequested_PermanentSmtpError_DoesNotRetry()
    {
        TestHarness harness = new(inMemoryMaxAttempts: 3, inMemoryBaseDelayMs: 10);
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        harness.Identity.RegisterUser(userId, "invalid@brainmemo.local");
        harness.EmailSender.OnSend = _ =>
            throw new SmtpException(SmtpStatusCode.MailboxUnavailable, "550 No such user");

        await harness.VerifyHandler.HandleAsync(
            new EmailVerificationRequested(eventId, FixedNow, userId, UuidV7.NewGuid(), "tok_perm_fail"));

        Assert.Equal(1, harness.EmailSender.AttemptCount);
        Assert.Empty(harness.RetryDelay.RecordedDelays);
        EmailDelivery persisted = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailDeliveryStatus.Failed, persisted.Status);
        Assert.Equal(1, persisted.AttemptCount);
        Assert.Null(persisted.NextAttemptAt);
    }

    [Fact]
    public async Task DuplicateEvent_IsIdempotentAndDoesNotSendDuplicateEmail()
    {
        TestHarness harness = new();
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        harness.Identity.RegisterUser(userId, "dedup@brainmemo.local");
        EmailVerificationRequested evt = new(eventId, FixedNow, userId, UuidV7.NewGuid(), "tok_dedup");

        await harness.VerifyHandler.HandleAsync(evt);
        await harness.VerifyHandler.HandleAsync(evt);

        Assert.Single(harness.EmailSender.SentMessages);
        Assert.Single(harness.Repository.Items);
    }

    [Fact]
    public async Task AccountLocked_TransientFailure_SchedulesPersistentRetryThenSucceedsViaProcessor()
    {
        TestHarness harness = new(persistentMaxAttempts: 3, persistentBaseDelaySeconds: 60);
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        DateTimeOffset lockedUntil = FixedNow.AddDays(7);
        harness.Identity.RegisterUser(userId, "locked@brainmemo.local", AccountStatuses.LockedTemporary, lockedUntil, "Spam bình luận");

        harness.EmailSender.OnSend = attempt =>
        {
            if (attempt == 1)
            {
                throw new SmtpException(SmtpStatusCode.MailboxBusy, "Temporary busy");
            }
        };

        await harness.AccountLockedHandler.HandleAsync(
            new AccountLocked(eventId, FixedNow, userId, LockType.Temporary, lockedUntil, UuidV7.NewGuid()));

        EmailDelivery pending = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailDeliveryStatus.Pending, pending.Status);
        Assert.Equal(1, pending.AttemptCount);
        Assert.Equal(FixedNow.AddSeconds(60), pending.NextAttemptAt);
        Assert.Null(pending.SentAt);

        // Before next_attempt_at -> nothing processed
        int processedEarly = await harness.RetryProcessor.ProcessDueRetriesAsync();
        Assert.Equal(0, processedEarly);

        // Advance clock past next_attempt_at -> retry succeeds
        harness.Clock.UtcNow = FixedNow.AddSeconds(65);
        int processedDue = await harness.RetryProcessor.ProcessDueRetriesAsync();
        Assert.Equal(1, processedDue);
        Assert.Equal(EmailDeliveryStatus.Sent, pending.Status);
        Assert.Equal(2, pending.AttemptCount);
        Assert.Null(pending.NextAttemptAt);
        Assert.Equal(harness.Clock.UtcNow, pending.SentAt);
        Assert.Single(harness.EmailSender.SentMessages);
    }

    [Fact]
    public async Task AccountLocked_ExhaustsPersistentRetries_MarksFailedAndStopsRetrying()
    {
        TestHarness harness = new(persistentMaxAttempts: 2, persistentBaseDelaySeconds: 30);
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();
        harness.Identity.RegisterUser(userId, "fail-lock@brainmemo.local", AccountStatuses.LockedPermanent, null, "Vi phạm nghiêm trọng");
        harness.EmailSender.OnSend = _ => throw new TimeoutException("SMTP unreachable");

        await harness.AccountLockedHandler.HandleAsync(
            new AccountLocked(eventId, FixedNow, userId, LockType.Permanent, null, UuidV7.NewGuid()));

        EmailDelivery delivery = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(1, delivery.AttemptCount);

        harness.Clock.UtcNow = FixedNow.AddSeconds(40);
        int processed = await harness.RetryProcessor.ProcessDueRetriesAsync();
        Assert.Equal(1, processed);
        Assert.Equal(EmailDeliveryStatus.Failed, delivery.Status);
        Assert.Equal(2, delivery.AttemptCount);
        Assert.Null(delivery.NextAttemptAt);

        // No further infinite retries
        harness.Clock.UtcNow = FixedNow.AddHours(1);
        Assert.Equal(0, await harness.RetryProcessor.ProcessDueRetriesAsync());
    }

    [Fact]
    public async Task InvalidOrIncompleteEvents_AreIgnoredSafelyWithoutThrowing()
    {
        TestHarness harness = new();

        await harness.VerifyHandler.HandleAsync(new EmailVerificationRequested(Guid.Empty, FixedNow, UuidV7.NewGuid(), UuidV7.NewGuid(), "tok"));
        await harness.VerifyHandler.HandleAsync(new EmailVerificationRequested(UuidV7.NewGuid(), FixedNow, Guid.Empty, UuidV7.NewGuid(), "tok"));
        await harness.VerifyHandler.HandleAsync(new EmailVerificationRequested(UuidV7.NewGuid(), FixedNow, UuidV7.NewGuid(), UuidV7.NewGuid(), "   "));
        await harness.ResetHandler.HandleAsync(new PasswordResetRequested(UuidV7.NewGuid(), FixedNow, UuidV7.NewGuid(), UuidV7.NewGuid(), string.Empty));
        await harness.AccountLockedHandler.HandleAsync(new AccountLocked(Guid.Empty, FixedNow, UuidV7.NewGuid(), LockType.Permanent, null, UuidV7.NewGuid()));

        Assert.Empty(harness.EmailSender.SentMessages);
        Assert.Empty(harness.Repository.Items);
    }

    [Fact]
    public async Task MissingRecipientEmailFromIdentity_MarksDeliveryFailedWithoutCallingSmtp()
    {
        TestHarness harness = new();
        Guid userId = UuidV7.NewGuid();
        Guid eventId = UuidV7.NewGuid();

        await harness.VerifyHandler.HandleAsync(
            new EmailVerificationRequested(eventId, FixedNow, userId, UuidV7.NewGuid(), "tok_missing_user"));

        Assert.Equal(0, harness.EmailSender.AttemptCount);
        EmailDelivery persisted = Assert.Single(harness.Repository.Items);
        Assert.Equal(EmailDeliveryStatus.Failed, persisted.Status);
        Assert.Equal(0, persisted.AttemptCount);
        Assert.Null(persisted.NextAttemptAt);
    }

    [Fact]
    public void EmailDeliveryDomain_TokenTemplatesForbidPersistentRetrySchedule()
    {
        EmailDelivery delivery = EmailDelivery.Create(
            UuidV7.NewGuid(),
            UuidV7.NewGuid(),
            EmailTemplate.VerifyEmail,
            UuidV7.NewGuid(),
            FixedNow);

        Assert.Throws<InvalidOperationException>(() =>
            delivery.ScheduleRetry("error", FixedNow, FixedNow.AddMinutes(1)));
    }

    private sealed class TestHarness
    {
        public InMemoryEmailDeliveryRepository Repository { get; } = new();
        public FakeIdentityContract Identity { get; } = new();
        public FakeEmailSender EmailSender { get; } = new();
        public RecordingRetryDelay RetryDelay { get; } = new();
        public MutableClock Clock { get; } = new(FixedNow);
        public CapturingLogger<TokenEmailDeliveryCoordinator> Logger { get; } = new();
        public CapturingLogger<AccountLockedHandler> LockLogger { get; } = new();
        public EmailVerificationRequestedHandler VerifyHandler { get; }
        public PasswordResetRequestedHandler ResetHandler { get; }
        public AccountLockedHandler AccountLockedHandler { get; }
        public AccountLockedEmailRetryProcessor RetryProcessor { get; }

        public TestHarness(
            int inMemoryMaxAttempts = 3,
            int inMemoryBaseDelayMs = 0,
            int persistentMaxAttempts = 5,
            int persistentBaseDelaySeconds = 60)
        {
            IOptions<NotificationOptions> options = Options.Create(new NotificationOptions
            {
                FrontendBaseUrl = "http://localhost:5173",
                InMemoryMaxAttempts = inMemoryMaxAttempts,
                InMemoryBaseDelayMs = inMemoryBaseDelayMs,
                PersistentMaxAttempts = persistentMaxAttempts,
                PersistentBaseDelaySeconds = persistentBaseDelaySeconds,
            });

            EmailTemplateRenderer renderer = new(options);
            TokenEmailDeliveryCoordinator coordinator = new(
                Repository,
                Identity,
                EmailSender,
                RetryDelay,
                Clock,
                options,
                Logger);

            VerifyHandler = new EmailVerificationRequestedHandler(coordinator, renderer);
            ResetHandler = new PasswordResetRequestedHandler(coordinator, renderer);
            AccountLockedHandler = new AccountLockedHandler(
                Repository,
                Identity,
                renderer,
                EmailSender,
                Clock,
                options,
                LockLogger);
            RetryProcessor = new AccountLockedEmailRetryProcessor(
                Repository,
                AccountLockedHandler,
                Clock,
                options);
        }
    }

    private sealed class MutableClock(DateTimeOffset initial) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = initial;
    }

    private sealed class RecordingRetryDelay : IEmailRetryDelay
    {
        public List<TimeSpan> RecordedDelays { get; } = [];

        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
        {
            RecordedDelays.Add(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public List<EmailMessage> SentMessages { get; } = [];
        public int AttemptCount { get; private set; }
        public Action<int>? OnSend { get; set; }

        public Task Send(EmailMessage message, CancellationToken ct = default)
        {
            AttemptCount++;
            OnSend?.Invoke(AttemptCount);
            SentMessages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryEmailDeliveryRepository : IEmailDeliveryRepository
    {
        public List<EmailDelivery> Items { get; } = [];

        public Task<EmailDelivery?> FindBySourceEventAsync(Guid sourceEventId, EmailTemplate template, CancellationToken ct = default) =>
            Task.FromResult(Items.FirstOrDefault(x => x.SourceEventId == sourceEventId && x.Template == template));

        public Task<bool> TryInsertAsync(EmailDelivery delivery, CancellationToken ct = default)
        {
            if (Items.Any(x => x.SourceEventId == delivery.SourceEventId && x.Template == delivery.Template))
            {
                return Task.FromResult(false);
            }

            Items.Add(delivery);
            return Task.FromResult(true);
        }

        public Task UpdateAsync(EmailDelivery delivery, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<EmailDelivery>> GetDuePendingAccountLockedAsync(DateTimeOffset utcNow, int batchSize, CancellationToken ct = default)
        {
            IReadOnlyList<EmailDelivery> due = Items
                .Where(x => x.Template == EmailTemplate.AccountLocked
                    && x.Status == EmailDeliveryStatus.Pending
                    && x.NextAttemptAt.HasValue
                    && x.NextAttemptAt.Value <= utcNow)
                .OrderBy(x => x.NextAttemptAt)
                .Take(batchSize)
                .ToArray();
            return Task.FromResult(due);
        }
    }

    private sealed class FakeIdentityContract : IIdentityContract
    {
        private readonly Dictionary<Guid, (string Email, AccountStatusDto Status)> _users = [];

        public void RegisterUser(
            Guid userId,
            string email,
            string status = AccountStatuses.Active,
            DateTimeOffset? lockedUntil = null,
            string? lockReason = null)
        {
            _users[userId] = (email, new AccountStatusDto(status, lockedUntil, lockReason, EmailVerified: true));
        }

        public Task<Result<AccountStatusDto>> GetAccountStatus(Guid userId, CancellationToken ct = default) =>
            _users.TryGetValue(userId, out var entry)
                ? Task.FromResult(Result.Success(entry.Status))
                : Task.FromResult(Result.Failure<AccountStatusDto>(new Error(ErrorCodes.NotFound, "Not found")));

        public Task<Result<bool>> IsAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(false));

        public Task<Result<bool>> IsLastAdmin(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Result.Success(false));

        public Task<Result<IReadOnlyList<UserSummaryDto>>> GetUserSummary(IReadOnlyList<Guid> userIds, CancellationToken ct = default)
        {
            IReadOnlyList<UserSummaryDto> found = userIds
                .Where(_users.ContainsKey)
                .Select(id => new UserSummaryDto(id, _users[id].Status.Status, FixedNow, _users[id].Email))
                .ToArray();
            return Task.FromResult(Result.Success(found));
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

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(formatter(state, exception));
        }
    }
}
