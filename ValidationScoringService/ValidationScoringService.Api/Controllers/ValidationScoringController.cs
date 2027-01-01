using System;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Extensions;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Managers;

namespace ValidationScoringService.Api.Controllers;

[ApiController]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
[Route("api/[controller]")]
public sealed class ValidationScoringController : ControllerBase
{
    private readonly IValidationScoringManager manager;

    public ValidationScoringController(IValidationScoringManager manager)
    {
        this.manager = manager ?? throw new ArgumentNullException(nameof(manager));
    }

    [HttpPost("score-step")]
    public Task<ActionResult<VSScoreStepResponse>> ScoreStepAsync([FromBody] VSScoreStepRequest request, CancellationToken cancellationToken)
    {
        return ExecuteAsync(() => manager.ScoreStepAsync(request, cancellationToken));
    }

    [HttpPost("extract-claims")]
    public Task<ActionResult<VSExtractClaimsResponse>> ExtractClaimsAsync([FromBody] VSExtractClaimsRequest request, CancellationToken cancellationToken)
    {
        return ExecuteAsync(() => manager.ExtractClaimsAsync(request, cancellationToken));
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
        catch (HttpRequestException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, ex.Message);
        }
        catch (LLMResponseException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, ex.Message);
        }
        catch (TimeoutException ex)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, ex.Message);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
