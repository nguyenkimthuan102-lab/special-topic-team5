using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.SharedKernel.Results;

namespace BrainMemo.Discovery.Contracts;

/// <summary>
/// Rebuilds Discovery read models (<c>dsc_course_entry</c>, <c>dsc_course_activity_fact</c>)
/// idempotently from upstream module contracts without direct cross-module database queries.
/// </summary>
public interface IDiscoveryRebuildService
{
    Task<Result<DiscoveryRebuildReportDto>> RebuildAsync(CancellationToken ct = default);
}
