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

    // Upper bound for the tokens of one response. A response that is cut off at this limit is rejected.
    [Range(1, 128_000)]
    public int MaxOutputTokens { get; set; } = 4_000;

    // Time limit for a single call to the provider.
    [Range(1, 300)]
    public int AttemptTimeoutSeconds { get; set; } = 30;

    // Retries after a transient failure: a timeout, a network error, or the status 408, 429, or 5xx.
    [Range(1, 5)]
    public int MaxRetryAttempts { get; set; } = 2;

    // Time limit for a call including all retries. It must stay below the timeout of the calling service.
    [Range(2, 600)]
    public int TotalTimeoutSeconds { get; set; } = 80;

    public static bool IsSupportedModel(string? model)
    {
        return SupportedModels.Contains(model ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }
}
