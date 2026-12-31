using System.ComponentModel.DataAnnotations;

namespace ClaimMemoryService.Api.Clients;

public sealed class EmbeddingSettings
{
    [Required]
    public string Model { get; init; } = string.Empty;

    [Required]
    public string InputType { get; init; } = string.Empty;

    [Required]
    public Dictionary<string, int> Dimensions { get; init; } = [];
}
