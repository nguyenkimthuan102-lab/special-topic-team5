namespace BrainMemo.AI.Application.Options;

/// <summary>
/// Runtime options for comment moderation scanning and bounded background retries.
/// </summary>
public sealed class AiModerationOptions
{
    public const string SectionName = "AiModeration";

    public bool Enabled { get; set; } = true;

    public int MaxScanAttempts { get; set; } = 5;

    public int RetryBaseDelaySeconds { get; set; } = 30;

    public bool RetryWorkerEnabled { get; set; } = true;

    public TimeSpan RetryWorkerPollingInterval { get; set; } = TimeSpan.FromSeconds(30);

    public int RetryWorkerBatchSize { get; set; } = 20;

    /// <summary>
    /// Threshold after which an in-flight <c>PENDING</c> scan is treated as orphaned (e.g. after service crash/restart)
    /// and eligible for safe recovery by <c>AiModerationRetryWorker</c>.
    /// </summary>
    public int StalePendingRecoverySeconds { get; set; } = 120;

    public int GetNormalizedMaxAttempts() => Math.Clamp(MaxScanAttempts, 1, 20);

    public int GetNormalizedBaseDelaySeconds() => Math.Clamp(RetryBaseDelaySeconds, 1, 3600);

    public TimeSpan GetNormalizedPollingInterval() =>
        RetryWorkerPollingInterval < TimeSpan.FromSeconds(1)
            ? TimeSpan.FromSeconds(30)
            : RetryWorkerPollingInterval;

    public int GetNormalizedBatchSize() => Math.Clamp(RetryWorkerBatchSize, 1, 100);

    public TimeSpan GetNormalizedStalePendingThreshold() =>
        TimeSpan.FromSeconds(Math.Clamp(StalePendingRecoverySeconds, 30, 86_400));
}
