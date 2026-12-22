namespace BrainMemo.Notification.Application.Options;

/// <summary>
/// Configuration options for Notification email links and retry policies.
/// </summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notification";

    public string FrontendBaseUrl { get; set; } = "http://localhost:5173";

    public string VerifyEmailPath { get; set; } = "/verify-email";

    public string ResetPasswordPath { get; set; } = "/reset-password";

    public int InMemoryMaxAttempts { get; set; } = 3;

    public int InMemoryBaseDelayMs { get; set; } = 200;

    public int PersistentMaxAttempts { get; set; } = 5;

    public int PersistentBaseDelaySeconds { get; set; } = 60;

    public bool RetryWorkerEnabled { get; set; } = true;

    public TimeSpan RetryWorkerPollingInterval { get; set; } = TimeSpan.FromSeconds(30);

    public int RetryWorkerBatchSize { get; set; } = 20;

    public int GetNormalizedInMemoryMaxAttempts() => Math.Clamp(InMemoryMaxAttempts, 1, 10);

    public int GetNormalizedInMemoryBaseDelayMs() => Math.Clamp(InMemoryBaseDelayMs, 0, 10_000);

    public int GetNormalizedPersistentMaxAttempts() => Math.Clamp(PersistentMaxAttempts, 1, 20);

    public int GetNormalizedPersistentBaseDelaySeconds() => Math.Clamp(PersistentBaseDelaySeconds, 1, 3600);

    public int GetNormalizedRetryWorkerBatchSize() => Math.Clamp(RetryWorkerBatchSize, 1, 100);

    public TimeSpan GetNormalizedPollingInterval() =>
        RetryWorkerPollingInterval >= TimeSpan.FromSeconds(1)
            ? RetryWorkerPollingInterval
            : TimeSpan.FromSeconds(30);
}
