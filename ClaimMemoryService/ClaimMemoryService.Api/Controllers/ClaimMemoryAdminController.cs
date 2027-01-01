using System.Net.Mime;
using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Managers;
using ClaimMemoryService.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClaimMemoryService.Api.Controllers;

// Separate controller: an action-level [Authorize] scheme would be combined with the
// JWT scheme of ClaimMemoryController, so a user token would also grant access.
[ApiController]
[Authorize(AuthenticationSchemes = AdminApiKeyAuthenticationHandler.SchemeName)]
[Produces(MediaTypeNames.Application.Json)]
[Route("api/ClaimMemory/Admin")]
public sealed class ClaimMemoryAdminController(IClaimMemoryManager manager) : ControllerBase
{
    [HttpPost("Reembed")]
    public async Task<ActionResult<ReembedResponse>> ReembedAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await manager.ReembedAsync(cancellationToken).ConfigureAwait(false));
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
