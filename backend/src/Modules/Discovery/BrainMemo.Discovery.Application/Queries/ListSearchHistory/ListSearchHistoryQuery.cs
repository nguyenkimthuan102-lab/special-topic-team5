using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.SharedKernel.Results;
using MediatR;

namespace BrainMemo.Discovery.Application.Queries.ListSearchHistory;

public sealed record ListSearchHistoryQuery(Guid UserId) : IRequest<Result<IReadOnlyList<DiscoverySearchHistoryItemDto>>>;

internal sealed class ListSearchHistoryQueryHandler(
    IDiscoveryRepository repository) : IRequestHandler<ListSearchHistoryQuery, Result<IReadOnlyList<DiscoverySearchHistoryItemDto>>>
{
    private const int DefaultLimit = 20;

    public async Task<Result<IReadOnlyList<DiscoverySearchHistoryItemDto>>> Handle(
        ListSearchHistoryQuery request,
        CancellationToken cancellationToken)
    {
        if (request.UserId == Guid.Empty)
        {
            return Result.Failure<IReadOnlyList<DiscoverySearchHistoryItemDto>>(
                Error.Unauthenticated("Cần đăng nhập để xem lịch sử tìm kiếm."));
        }

        IReadOnlyList<SearchHistoryEntry> entries = await repository
            .ListSearchHistoryAsync(request.UserId, DefaultLimit, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<DiscoverySearchHistoryItemDto> items = entries
            .Select(static e => new DiscoverySearchHistoryItemDto(e.QueryText, e.CreatedAt))
            .ToArray();

        return Result.Success(items);
    }
}
