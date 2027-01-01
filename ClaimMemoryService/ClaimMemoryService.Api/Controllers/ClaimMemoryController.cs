using System.Net.Mime;
using System.Security.Claims;
using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Extensions;
using ClaimMemoryService.Api.Managers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimMemoryService.Api.Controllers;

[ApiController]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
[Route("api/[controller]")]
public sealed class ClaimMemoryController(IClaimMemoryManager manager) : ControllerBase
{
    [HttpPost("Claims/Search")]
    public Task<ActionResult<SearchResponse>> SearchAsync(
        [FromBody] SearchRequest request, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.SearchAsync(userId, request, cancellationToken))
            : Task.FromResult<ActionResult<SearchResponse>>(Unauthorized());

    [HttpPost("Claims/Create")]
    public Task<ActionResult<CreateResponse>> CreateAsync(
        [FromBody] CreateRequest request, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.CreateAsync(userId, request, cancellationToken))
            : Task.FromResult<ActionResult<CreateResponse>>(Unauthorized());

    [HttpPost("Claims/Seen")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> SeenAsync([FromBody] SeenRequest request, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.SeenAsync(userId, request, cancellationToken))
            : Task.FromResult<IActionResult>(Unauthorized());

    [HttpPost("Claims/Supersede")]
    public Task<ActionResult<SupersedeResponse>> SupersedeAsync(
        [FromBody] SupersedeRequest request, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.SupersedeAsync(userId, request, cancellationToken))
            : Task.FromResult<ActionResult<SupersedeResponse>>(Unauthorized());

    [HttpPost("Claims/RefuteByValidation")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> RefuteByValidationAsync(
        [FromBody] RefuteByValidationRequest request, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.RefuteByValidationAsync(userId, request.ValidationId, cancellationToken))
            : Task.FromResult<IActionResult>(Unauthorized());

    [HttpDelete("Claims/DeleteByValidation")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteByValidationAsync([FromQuery] Guid validationId, CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.DeleteByValidationAsync(userId, validationId, cancellationToken))
            : Task.FromResult<IActionResult>(Unauthorized());

    [HttpDelete("Claims/DeleteAllForUser")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> DeleteAllForUserAsync(CancellationToken cancellationToken) =>
        TryGetCurrentUserId(out var userId)
            ? ExecuteAsync(() => manager.DeleteAllForUserAsync(userId, cancellationToken))
            : Task.FromResult<IActionResult>(Unauthorized());

    private bool TryGetCurrentUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId != Guid.Empty;

    private async Task<ActionResult<T>> ExecuteAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action().ConfigureAwait(false));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.ClientMessage);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ClaimConflictException exception)
        {
            return Conflict(exception.Message);
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }
        catch (TimeoutException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout);
        }
    }

    private async Task<IActionResult> ExecuteAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
            return NoContent();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.ClientMessage);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ClaimConflictException exception)
        {
            return Conflict(exception.Message);
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status502BadGateway);
        }
        catch (TimeoutException)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout);
        }
    }
}
