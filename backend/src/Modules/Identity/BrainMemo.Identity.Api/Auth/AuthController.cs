using BrainMemo.Identity.Application.Auth.Commands.Register;
using BrainMemo.Identity.Application.Auth.Commands.VerifyEmail;
using BrainMemo.SharedKernel.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BrainMemo.WebApi.Errors;

namespace BrainMemo.Identity.Api.Auth;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(ISender sender) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<IActionResult> Register([FromBody] CredentialsRequest request, CancellationToken ct)
    {
        Result result = await sender.Send(new RegisterCommand(request.Email, request.Password, request.DisplayName), ct);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created)
            : result.ToActionResult(HttpContext);
    }

    [AllowAnonymous]
    [HttpPost("verify-email")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request, CancellationToken ct)
    {
        Result result = await sender.Send(new VerifyEmailCommand(request.Token), ct);
        return result.IsSuccess ? NoContent() : result.ToActionResult(HttpContext);
    }
}