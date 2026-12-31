using System.ComponentModel.DataAnnotations;

namespace ClaimMemoryService.Api.Security;

public sealed class AdminSettings
{
    [Required]
    public string ApiKey { get; init; } = string.Empty;
}
