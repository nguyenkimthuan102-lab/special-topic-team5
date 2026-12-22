using BrainMemo.Notification.Application.Abstractions;

namespace BrainMemo.Notification.Infrastructure.Email;

/// <summary>
/// Production delay implementation using <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
/// </summary>
internal sealed class SystemEmailRetryDelay : IEmailRetryDelay
{
    public Task DelayAsync(TimeSpan delay, CancellationToken ct = default) =>
        delay > TimeSpan.Zero ? Task.Delay(delay, ct) : Task.CompletedTask;
}
