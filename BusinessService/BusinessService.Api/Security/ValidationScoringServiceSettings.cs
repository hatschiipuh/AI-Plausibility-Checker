using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Security;

public sealed class ValidationScoringServiceSettings
{
    public const string ApiKeyHeaderName = "X-Api-Key";

    // Shared with ValidationScoringService, which serves only callers that send this key.
    [Required]
    public string ApiKey { get; init; } = string.Empty;
}
