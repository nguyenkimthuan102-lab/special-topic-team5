namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Configuration options for the internal Python PhoBERT AI moderation service.
/// Maps to environment variables <c>PhoBert__BaseUrl</c>, <c>PhoBert__InternalApiKey</c>, etc.
/// </summary>
public sealed class PhoBertOptions
{
    public const string SectionName = "PhoBert";
    public const int DefaultTimeoutSeconds = 10;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 120;
    public const int DefaultMaxRetries = 2;
    public const int MaxAllowedRetries = 5;
    public const int DefaultRetryBaseDelayMs = 200;
    public const int MaxRetryBaseDelayMs = 10_000;

    public bool Enabled { get; set; } = true;

    public string BaseUrl { get; set; } = "http://localhost:8000";

    /// <summary>
    /// Internal API key sent via <c>X-Internal-Api-Key</c>. Must be provided via environment variable or secret store.
    /// </summary>
    public string InternalApiKey { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>
    /// Maximum number of retries for transient failures only (timeout, network, HTTP 500/503).
    /// </summary>
    public int MaxRetries { get; set; } = DefaultMaxRetries;

    /// <summary>
    /// Initial exponential backoff delay in milliseconds before retrying a transient failure.
    /// </summary>
    public int RetryBaseDelayMs { get; set; } = DefaultRetryBaseDelayMs;

    /// <summary>
    /// When true and <see cref="Enabled"/> is true, startup validation fails if <see cref="InternalApiKey"/> is missing.
    /// Automatically enforced outside Development and Testing environments.
    /// </summary>
    public bool RequireApiKey { get; set; }

    public TimeSpan GetTimeout() => TimeSpan.FromSeconds(TimeoutSeconds);

    public Uri GetNormalizedBaseUri()
    {
        string normalized = BaseUrl.TrimEnd('/') + "/";
        return new Uri(normalized, UriKind.Absolute);
    }
}
