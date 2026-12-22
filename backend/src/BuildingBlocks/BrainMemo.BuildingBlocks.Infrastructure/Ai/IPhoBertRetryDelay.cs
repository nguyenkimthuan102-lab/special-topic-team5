namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Abstraction over retry backoff delays to keep resilience tests fast and deterministic.
/// </summary>
public interface IPhoBertRetryDelay
{
    Task DelayAsync(TimeSpan delay, CancellationToken ct);
}

internal sealed class SystemPhoBertRetryDelay : IPhoBertRetryDelay
{
    public Task DelayAsync(TimeSpan delay, CancellationToken ct) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, ct);
}
