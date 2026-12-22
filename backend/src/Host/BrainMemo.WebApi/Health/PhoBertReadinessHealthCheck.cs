using BrainMemo.BuildingBlocks.Abstractions.Ai;
using BrainMemo.BuildingBlocks.Infrastructure.Ai;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace BrainMemo.WebApi.Health;

/// <summary>
/// Reports PhoBERT AI service readiness on <c>/health/ready</c> without exposing secrets or credentials.
/// </summary>
public sealed class PhoBertReadinessHealthCheck(
    IPhoBertClient phoBertClient,
    IOptions<PhoBertOptions> options) : IHealthCheck
{
    private readonly IPhoBertClient _phoBertClient = phoBertClient ?? throw new ArgumentNullException(nameof(phoBertClient));
    private readonly PhoBertOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return HealthCheckResult.Healthy(
                "PhoBERT AI client is disabled.",
                data: new Dictionary<string, object>
                {
                    ["status"] = "disabled",
                });
        }

        PhoBertReadinessStatus readiness = await _phoBertClient
            .IsReadyAsync(cancellationToken)
            .ConfigureAwait(false);

        if (readiness.IsReady)
        {
            Dictionary<string, object> data = new()
            {
                ["status"] = readiness.Status,
            };

            if (!string.IsNullOrWhiteSpace(readiness.ModelVersion))
            {
                data["modelVersion"] = readiness.ModelVersion;
            }

            return HealthCheckResult.Healthy("PhoBERT AI service is ready.", data);
        }

        Dictionary<string, object> unhealthyData = new()
        {
            ["status"] = readiness.Status,
        };

        if (!string.IsNullOrWhiteSpace(readiness.DiagnosticCode))
        {
            unhealthyData["diagnosticCode"] = readiness.DiagnosticCode;
        }

        return HealthCheckResult.Unhealthy(
            $"PhoBERT AI service is not ready ({readiness.DiagnosticCode ?? readiness.Status}).",
            data: unhealthyData);
    }
}
