using BrainMemo.Identity.Application.Auth.Commands.Register;
using BrainMemo.Identity.Application.Auth.Commands.VerifyEmail;
using BrainMemo.SharedKernel.Results;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created) : ToProblem(result.Error);
    }

    [AllowAnonymous]
    [HttpPost("verify-email")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request, CancellationToken ct)
    {
        Result result = await sender.Send(new VerifyEmailCommand(request.Token), ct);
        return result.IsSuccess ? NoContent() : ToProblem(result.Error);
    }

    private ObjectResult ToProblem(Error error)
    {
        int status = error.Code switch
        {
            ErrorCodes.EmailTaken => StatusCodes.Status409Conflict,
            ErrorCodes.ValidationFailed => StatusCodes.Status422UnprocessableEntity,
            ErrorCodes.TokenInvalidOrExpired => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status400BadRequest,
        };
        ProblemDetails problem = new()
        {
            Status = status,
            Title = error.Message,
            Type = "about:blank",
            Instance = HttpContext.Request.Path,
        };
        problem.Extensions["code"] = error.Code;
        ObjectResult result = new(problem) { StatusCode = status };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }
}