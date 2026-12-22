namespace BrainMemo.BuildingBlocks.Abstractions.Ai;

/// <summary>
/// Legacy moderation score DTO preserved for backwards compatibility with <see cref="IPhoBertClient.Score"/>.
/// </summary>
public sealed record ModerationScore(
    double Score,
    bool Flagged,
    string? Label = null,
    string? Model = null);

/// <summary>
/// Client for the internal Python PhoBERT ONNX moderation service.
/// All returned classifications are strictly advisory; Backend and Admin own final moderation decisions.
/// </summary>
public interface IPhoBertClient
{
    /// <summary>
    /// Backwards-compatible scoring endpoint (<c>POST /score</c>).
    /// </summary>
    Task<ModerationScore> Score(string text, CancellationToken ct = default);

    /// <summary>
    /// Evaluates a single comment using <c>POST /v1/moderate</c>.
    /// </summary>
    Task<PhoBertModerationResult> ModerateAsync(
        PhoBertModerationRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Evaluates a batch of 1 to 128 comments using <c>POST /v1/moderate/batch</c>.
    /// </summary>
    Task<IReadOnlyList<PhoBertModerationResult>> ModerateBatchAsync(
        IReadOnlyList<PhoBertModerationRequest> requests,
        CancellationToken ct = default);

    /// <summary>
    /// Retrieves active model and threshold metadata from <c>GET /v1/info</c>.
    /// </summary>
    Task<PhoBertServiceInfo> GetInfoAsync(CancellationToken ct = default);

    /// <summary>
    /// Checks readiness via <c>GET /ready</c> without exposing internal secrets.
    /// </summary>
    Task<PhoBertReadinessStatus> IsReadyAsync(CancellationToken ct = default);
}
