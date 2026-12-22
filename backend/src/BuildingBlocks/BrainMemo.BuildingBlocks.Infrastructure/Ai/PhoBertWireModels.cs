using System.Text.Json.Serialization;

namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Snake-case wire payloads matching <c>ai-service/src/serving/schemas.py</c> and <c>ai-service/src/serving/app.py</c>.
/// Nullable value types are intentionally used on responses so missing JSON fields fail strict schema validation
/// rather than silently coercing to default values.
/// </summary>
internal sealed record WireCommentInput(
    [property: JsonPropertyName("comment_id")] string CommentId,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("user_id")] string? UserId = null,
    [property: JsonPropertyName("post_id")] string? PostId = null);

internal sealed record WireBatchModerationRequest(
    [property: JsonPropertyName("comments")] IReadOnlyList<WireCommentInput> Comments);

internal sealed record WireScoreRequest(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("comment_id")] string? CommentId = null);

internal sealed class WireModerationResult
{
    [JsonPropertyName("comment_id")]
    public string? CommentId { get; init; }

    [JsonPropertyName("model_version")]
    public string? ModelVersion { get; init; }

    [JsonPropertyName("action")]
    public string? Action { get; init; }

    [JsonPropertyName("recommended_action")]
    public string? RecommendedAction { get; init; }

    [JsonPropertyName("is_violation")]
    public bool? IsViolation { get; init; }

    [JsonPropertyName("auto_hide")]
    public bool? AutoHide { get; init; }

    [JsonPropertyName("notify_admin")]
    public bool? NotifyAdmin { get; init; }

    [JsonPropertyName("violation_score")]
    public double? ViolationScore { get; init; }

    [JsonPropertyName("predicted_label")]
    public string? PredictedLabel { get; init; }

    [JsonPropertyName("calibrated_probs")]
    public Dictionary<string, double>? CalibratedProbs { get; init; }

    [JsonPropertyName("trigger_layer")]
    public string? TriggerLayer { get; init; }

    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    [JsonPropertyName("latency_ms")]
    public double? LatencyMs { get; init; }

    [JsonPropertyName("sentiment")]
    public string? Sentiment { get; init; }

    [JsonPropertyName("negative_score")]
    public double? NegativeScore { get; init; }

    [JsonPropertyName("sentiment_probs")]
    public Dictionary<string, double>? SentimentProbs { get; init; }

    [JsonPropertyName("toxic_attitude_score")]
    public double? ToxicAttitudeScore { get; init; }

    [JsonPropertyName("constructive_score")]
    public double? ConstructiveScore { get; init; }

    [JsonPropertyName("attitude_flag")]
    public bool? AttitudeFlag { get; init; }
}

internal sealed class WireScoreResponse
{
    [JsonPropertyName("score")]
    public double? Score { get; init; }

    [JsonPropertyName("flagged")]
    public bool? Flagged { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("model")]
    public string? Model { get; init; }

    [JsonPropertyName("action")]
    public string? Action { get; init; }

    [JsonPropertyName("recommended_action")]
    public string? RecommendedAction { get; init; }
}

internal sealed class WireServiceInfoResponse
{
    [JsonPropertyName("model_version")]
    public string? ModelVersion { get; init; }

    [JsonPropertyName("onnx_file")]
    public string? OnnxFile { get; init; }

    [JsonPropertyName("lexical_ensemble")]
    public bool? LexicalEnsemble { get; init; }

    [JsonPropertyName("lexical_alpha")]
    public double? LexicalAlpha { get; init; }

    [JsonPropertyName("attitude_detector")]
    public bool? AttitudeDetector { get; init; }

    [JsonPropertyName("sarcasm_detector")]
    public bool? SarcasmDetector { get; init; }

    [JsonPropertyName("sentiment_enabled")]
    public bool? SentimentEnabled { get; init; }

    [JsonPropertyName("t_low")]
    public double? TLow { get; init; }

    [JsonPropertyName("t_high")]
    public double? THigh { get; init; }

    [JsonPropertyName("t_attitude")]
    public double? TAttitude { get; init; }

    [JsonPropertyName("advisory_only")]
    public bool? AdvisoryOnly { get; init; }
}

internal sealed class WireReadyResponse
{
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("model_version")]
    public string? ModelVersion { get; init; }
}
