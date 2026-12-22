using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Infrastructure.Background;

/// <summary>
/// Background worker polling <c>ntf_email_delivery</c> for due <c>ACCOUNT_LOCKED</c> retries.
/// Never crashes host startup if DB or SMTP is unavailable.
/// </summary>
public sealed class AccountLockedEmailRetryWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<NotificationOptions> options,
    ILogger<AccountLockedEmailRetryWorker> logger) : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly NotificationOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;
    private readonly ILogger<AccountLockedEmailRetryWorker> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly SemaphoreSlim _runLock = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.RetryWorkerEnabled)
        {
            _logger.LogInformation("AccountLockedEmailRetryWorker is disabled by configuration.");
            return;
        }

        TimeSpan interval = _options.GetNormalizedPollingInterval();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "AccountLockedEmailRetryWorker iteration failed ({ExceptionType}): {Message}",
                    ex.GetType().Name,
                    ex.Message);
            }
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        await _runLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            IAccountLockedEmailProcessor processor = scope.ServiceProvider
                .GetRequiredService<IAccountLockedEmailProcessor>();

            return await processor.ProcessDueRetriesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _runLock.Release();
        }
    }

    public override void Dispose()
    {
        _runLock.Dispose();
        base.Dispose();
    }
}
