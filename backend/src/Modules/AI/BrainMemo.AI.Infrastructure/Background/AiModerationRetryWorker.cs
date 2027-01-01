using BrainMemo.AI.Application.Options;
using BrainMemo.AI.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.AI.Infrastructure.Background;

/// <summary>
/// Periodically retries <c>PENDING_RETRY</c> AI moderation scans after transient PhoBERT or Moderation failures.
/// Non-transient failures (e.g. HTTP 401/422 or schema errors) are persisted as <c>FAILED</c> and never retried blindly.
/// </summary>
public sealed class AiModerationRetryWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AiModerationOptions> options,
    ILogger<AiModerationRetryWorker> logger) : BackgroundService
{
    private readonly AiModerationOptions _options = options.Value;
    private readonly SemaphoreSlim _passLock = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !_options.RetryWorkerEnabled)
        {
            logger.LogInformation("AiModerationRetryWorker is disabled by configuration.");
            return;
        }

        TimeSpan interval = _options.GetNormalizedPollingInterval();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSinglePassAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected failure during AiModerationRetryWorker pass.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async Task<int> RunSinglePassAsync(CancellationToken ct = default)
    {
        await _passLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using IServiceScope scope = scopeFactory.CreateScope();
            ICommentModerationService moderationService = scope.ServiceProvider.GetRequiredService<ICommentModerationService>();
            return await moderationService.ProcessDueRetriesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _passLock.Release();
        }
    }

    public override void Dispose()
    {
        _passLock.Dispose();
        base.Dispose();
    }
}
