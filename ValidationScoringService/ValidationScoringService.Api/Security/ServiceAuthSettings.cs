using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Security;

public sealed class ServiceAuthSettings
{
    // Shared with BusinessService, the only intended caller of this service.
    [Required]
    public string ApiKey { get; init; } = string.Empty;
}
