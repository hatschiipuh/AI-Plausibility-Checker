using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Llm;

public sealed class PerplexitySettings
{
    public static IReadOnlyCollection<string> SupportedModels { get; } =
        ["perplexity/sonar"];

    [Required]
    public string ApiKey { get; set; } = string.Empty;

    [Required]
    [Url]
    public string BaseUrl { get; set; } = "https://api.perplexity.ai";

    [Required]

    public string Model { get; set; } = "perplexity/sonar";

    public static bool IsSupportedModel(string? model)
    {
        return SupportedModels.Contains(model ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }
}
