using System.ComponentModel.DataAnnotations;

namespace ClaimMemoryService.Api.Clients;

public sealed class PerplexitySettings
{
    [Required]
    [Url]
    public string BaseUrl { get; init; } = string.Empty;

    [Required]
    public string ApiKey { get; init; } = string.Empty;
}
