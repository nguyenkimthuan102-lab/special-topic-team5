using BrainMemo.Discovery.Application.Abstractions;
using BrainMemo.Discovery.Application.Common;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.Discovery.Domain.Enums;
using BrainMemo.SharedKernel.Results;
using BrainMemo.SharedKernel.Time;
using MediatR;

namespace BrainMemo.Discovery.Application.Queries.GetTop10;

public sealed record GetTop10Query(
    string? Metric,
    string? Window,
    Guid? ViewerUserId) : IRequest<Result<IReadOnlyList<DiscoveryTop10ItemDto>>>;

internal sealed class GetTop10QueryHandler(
    IDiscoveryRepository repository,
    DiscoveryCourseCardMapper cardMapper,
    IClock clock) : IRequestHandler<GetTop10Query, Result<IReadOnlyList<DiscoveryTop10ItemDto>>>
{
    private const int TopLimit = 10;

    public async Task<Result<IReadOnlyList<DiscoveryTop10ItemDto>>> Handle(
        GetTop10Query request,
        CancellationToken cancellationToken)
    {
        if (!DiscoveryEnumCodec.TryParseTop10Metric(request.Metric, out DiscoveryTop10Metric metric))
        {
            return Result.Failure<IReadOnlyList<DiscoveryTop10ItemDto>>(
                Error.Validation("Tiêu chí xếp hạng (metric) không hợp lệ. Chỉ hỗ trợ LEARNERS, REVIEWS hoặc NOMINATIONS."));
        }

        if (!DiscoveryEnumCodec.TryParseTop10Window(request.Window, out DiscoveryTop10Window window))
        {
            return Result.Failure<IReadOnlyList<DiscoveryTop10ItemDto>>(
                Error.Validation("Khoảng thời gian (window) không hợp lệ. Chỉ hỗ trợ WEEK, MONTH hoặc ALL_TIME."));
        }

        IReadOnlyList<Top10CourseCount> ranked = await repository
            .GetTop10Async(metric, window, clock.UtcNow, TopLimit, cancellationToken)
            .ConfigureAwait(false);

        if (ranked.Count == 0)
        {
            return Result.Success<IReadOnlyList<DiscoveryTop10ItemDto>>([]);
        }

        IReadOnlyList<DiscoveryCourseCardDto> cards = await cardMapper
            .MapCardsAsync(ranked.Select(static r => r.Course).ToArray(), request.ViewerUserId, ct: cancellationToken)
            .ConfigureAwait(false);

        DiscoveryTop10ItemDto[] items = new DiscoveryTop10ItemDto[ranked.Count];
        for (int i = 0; i < ranked.Count; i++)
        {
            items[i] = new DiscoveryTop10ItemDto(
                Rank: i + 1,
                Count: ranked[i].Count,
                Course: cards[i]);
        }

        return Result.Success<IReadOnlyList<DiscoveryTop10ItemDto>>(items);
    }
}
