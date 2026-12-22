using System.Security.Claims;
using BrainMemo.Discovery.Application.Queries.GetHome;
using BrainMemo.Discovery.Application.Queries.GetTop10;
using BrainMemo.Discovery.Application.Queries.ListSearchHistory;
using BrainMemo.Discovery.Application.Queries.SearchCourses;
using BrainMemo.Discovery.Contracts.Dtos;
using BrainMemo.SharedKernel.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BrainMemo.Discovery.Api.Controllers;

[ApiController]
[Route("api/v1/discovery")]
public sealed class DiscoveryController(ISender sender) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("home")]
    [ProducesResponseType<DiscoveryHomeDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHome(CancellationToken ct)
    {
        Guid? viewerUserId = TryGetCurrentUserId(out Guid id) ? id : null;
        Result<DiscoveryHomeDto> result = await sender
            .Send(new GetHomeQuery(viewerUserId), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    [AllowAnonymous]
    [HttpGet("courses")]
    [ProducesResponseType<DiscoverySearchResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> SearchCourses(
        [FromQuery(Name = "q")] string? query,
        [FromQuery(Name = "tag")] string? tag,
        [FromQuery(Name = "accessMode")] string? accessMode,
        [FromQuery(Name = "status")] string? status,
        [FromQuery(Name = "sort")] string? sort,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "pageSize")] int pageSize = 20,
        CancellationToken ct = default)
    {
        Guid? viewerUserId = TryGetCurrentUserId(out Guid id) ? id : null;
        Result<DiscoverySearchResultDto> result = await sender
            .Send(new SearchCoursesQuery(query, tag, accessMode, status, sort, page, pageSize, viewerUserId), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    [AllowAnonymous]
    [HttpGet("top10")]
    [ProducesResponseType<IReadOnlyList<DiscoveryTop10ItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetTop10(
        [FromQuery(Name = "metric")] string? metric,
        [FromQuery(Name = "window")] string? window,
        CancellationToken ct = default)
    {
        Guid? viewerUserId = TryGetCurrentUserId(out Guid id) ? id : null;
        Result<IReadOnlyList<DiscoveryTop10ItemDto>> result = await sender
            .Send(new GetTop10Query(metric, window, viewerUserId), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    [Authorize]
    [HttpGet("search-history")]
    [ProducesResponseType<IReadOnlyList<DiscoverySearchHistoryItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ListSearchHistory(CancellationToken ct = default)
    {
        if (!TryGetCurrentUserId(out Guid userId))
        {
            return Unauthorized(Error.Unauthenticated("Phiên đăng nhập không hợp lệ."));
        }

        Result<IReadOnlyList<DiscoverySearchHistoryItemDto>> result = await sender
            .Send(new ListSearchHistoryQuery(userId), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        string? raw = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out userId);
    }
}
