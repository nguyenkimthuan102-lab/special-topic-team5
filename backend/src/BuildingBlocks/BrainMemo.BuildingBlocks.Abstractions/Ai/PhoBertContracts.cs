namespace BrainMemo.BuildingBlocks.Abstractions.Ai;

/// <summary>
/// Protocol limits matching <c>ai-service/src/serving/schemas.py</c> and <c>ai-service/src/serving/app.py</c>.
/// </summary>
public static class PhoBertModerationConstants
{
    public const string InternalApiKeyHeaderName = "X-Internal-Api-Key";
    public const int MaxTextLength = 20_000;
    public const int MaxCommentIdLength = 128;
    public const int MaxMetadataIdLength = 128;
    public const int MaxBatchSize = 128;
}

/// <summary>
/// Single comment input sent to <c>POST /v1/moderate</c> or <c>POST /v1/moderate/batch</c>.
/// </summary>
public sealed record PhoBertModerationRequest(
    string CommentId,
    string Text,
    string? UserId = null,
    string? PostId = null);

/// <summary>
/// Full advisory moderation output returned by PhoBERT AI service (<c>ModerationResult</c> schema).
/// Backend and Admin own all persistence, moderation state transitions, and final enforcement decisions.
/// </summary>
public sealed record PhoBertModerationResult(
    string CommentId,
    string ModelVersion,
    PhoBertModerationAction Action,
    PhoBertModerationAction RecommendedAction,
    bool IsViolation,
    bool AutoHideRecommended,
    bool NotifyAdminRecommended,
    double ViolationScore,
    string PredictedLabel,
    IReadOnlyDictionary<string, double> CalibratedProbs,
    string TriggerLayer,
    string Reason,
    double LatencyMs,
    string? Sentiment = null,
    double? NegativeScore = null,
    IReadOnlyDictionary<string, double>? SentimentProbs = null,
    double? ToxicAttitudeScore = null,
    double? ConstructiveScore = null,
    bool AttitudeFlag = false);

/// <summary>
/// Model and threshold metadata returned by <c>GET /v1/info</c>.
/// </summary>
public sealed record PhoBertServiceInfo(
    string ModelVersion,
    string OnnxFile,
    bool LexicalEnsemble,
    double LexicalAlpha,
    bool AttitudeDetector,
    bool SarcasmDetector,
    bool SentimentEnabled,
    double TLow,
    double THigh,
    double? TAttitude,
    bool AdvisoryOnly);

/// <summary>
/// Sanitized readiness snapshot returned by <c>GET /ready</c>.
/// Never carries secrets, credentials, or raw request content.
/// </summary>
public sealed record PhoBertReadinessStatus(
    bool IsReady,
    string Status,
    string? ModelVersion = null,
    PhoBertFailureKind? FailureKind = null,
    string? DiagnosticCode = null);
