using System.Net.Mime;
using System.Security.Claims;
using BusinessService.Api.Contracts;
using BusinessService.Api.Extensions;
using BusinessService.Api.Managers;
using BusinessService.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BusinessService.Api.Controllers;

[ApiController]
[Produces(MediaTypeNames.Application.Json)]
[Route("api/[controller]")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthManager manager;

    public AuthController(IAuthManager manager)
    {
        this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitSettings.PolicyName)]
    [HttpPost("register")]
    public Task<ActionResult<AuthResponse>> RegisterAsync(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(() => manager.RegisterAsync(request, cancellationToken));
    }

    [AllowAnonymous]
    [EnableRateLimiting(AuthRateLimitSettings.PolicyName)]
    [HttpPost("login")]
    public Task<ActionResult<AuthResponse>> LoginAsync(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(() => manager.LoginAsync(request, cancellationToken));
    }

    [Authorize]
    [HttpGet("me")]
    public Task<ActionResult<UserModel>> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Task.FromResult<ActionResult<UserModel>>(Unauthorized());
        }

        return ExecuteAsync(() => manager.GetCurrentUserAsync(currentUserId, cancellationToken));
    }

    [Authorize]
    [HttpDelete("me")]
    public async Task<ActionResult> DeleteCurrentUserAsync(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var currentUserId))
        {
            return Unauthorized();
        }

        try
        {
            await manager.DeleteCurrentUserAsync(currentUserId, cancellationToken).ConfigureAwait(false);
            return NoContent();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.ClientMessage);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex) when (ex.DownstreamFailureStatusCode is { } statusCode)
        {
            return StatusCode(statusCode);
        }
    }

    private async Task<ActionResult<T>> ExecuteAsync<T>(Func<Task<T>> action)
    {
        try
        {
            var result = await action().ConfigureAwait(false);
            return Ok(result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ex.ClientMessage);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(ex.Message);
        }
        catch (ConflictException ex)
        {
            return Conflict(ex.Message);
        }
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        userId = Guid.Empty;

        var claimValue = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claimValue, out userId);
    }
}
