using ClaimMemoryApiException = BusinessService.Api.Clients.ClaimMemoryService.ApiException;
using ValidationScoringApiException = BusinessService.Api.Clients.ValidationScoringService.ApiException;

namespace BusinessService.Api.Extensions;

public static class DownstreamExceptionExtensions
{
    extension(Exception exception)
    {
        // Status code for a failed call to a downstream service, or null for any other exception.
        // A timeout becomes 504, every other downstream failure 502.
        public int? DownstreamFailureStatusCode => exception switch
        {
            HttpRequestException => StatusCodes.Status502BadGateway,
            // HttpClient reports its own timeout as a TaskCanceledException with this inner exception.
            // A request aborted by the caller has no such inner exception and is not mapped.
            TaskCanceledException { InnerException: TimeoutException } => StatusCodes.Status504GatewayTimeout,
            ValidationScoringApiException scoringException => ToGatewayStatusCode(scoringException.StatusCode),
            ClaimMemoryApiException claimMemoryException => ToGatewayStatusCode(claimMemoryException.StatusCode),
            _ => null
        };
    }

    // A downstream service that timed out on its own dependency already answers with 504.
    private static int ToGatewayStatusCode(int downstreamStatusCode) =>
        downstreamStatusCode == StatusCodes.Status504GatewayTimeout
            ? StatusCodes.Status504GatewayTimeout
            : StatusCodes.Status502BadGateway;
}
