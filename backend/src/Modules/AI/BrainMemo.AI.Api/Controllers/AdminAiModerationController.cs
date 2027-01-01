using System.Security.Claims;
using BrainMemo.AI.Application.Moderation;
using BrainMemo.SharedKernel.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BrainMemo.AI.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/admin/ai/moderation-scans")]
public sealed class AdminAiModerationController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<AiModerationScanPageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListScans(
        [FromQuery] string? status = null,
        [FromQuery] bool? flagged = null,
        [FromQuery] Guid? targetId = null,
        [FromQuery] Guid? courseId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        if (!TryGetCurrentUserId(out Guid userId))
        {
            return Unauthorized(Error.Unauthenticated("Phiên đăng nhập không hợp lệ."));
        }

        Result<AiModerationScanPageDto> result = await sender
            .Send(new ListAiModerationScansQuery(userId, status, flagged, targetId, courseId, page, pageSize), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    [HttpGet("comments/{commentId:guid}")]
    [ProducesResponseType<AiModerationScanDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLatestForComment(
        [FromRoute] Guid commentId,
        CancellationToken ct = default)
    {
        if (!TryGetCurrentUserId(out Guid userId))
        {
            return Unauthorized(Error.Unauthenticated("Phiên đăng nhập không hợp lệ."));
        }

        Result<AiModerationScanDto> result = await sender
            .Send(new GetLatestCommentModerationScanQuery(userId, commentId), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    [HttpPost("{id:guid}/retry")]
    [ProducesResponseType<AiModerationScanDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RetryScan(
        [FromRoute] Guid id,
        CancellationToken ct = default)
    {
        if (!TryGetCurrentUserId(out Guid userId))
        {
            return Unauthorized(Error.Unauthenticated("Phiên đăng nhập không hợp lệ."));
        }

        Result<AiModerationScanDto> result = await sender
            .Send(new RetryAiModerationScanCommand(userId, id), ct)
            .ConfigureAwait(false);

        return result.IsSuccess ? Ok(result.Value) : new ObjectResult(result.Error);
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        string? raw = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.Identity?.Name;

        return Guid.TryParse(raw, out userId) && userId != Guid.Empty;
    }
}
