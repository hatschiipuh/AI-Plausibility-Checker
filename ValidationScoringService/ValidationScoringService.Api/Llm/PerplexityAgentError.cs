using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm;

public sealed class PerplexityAgentError
{
    [JsonPropertyName("code")]
    public string? Code { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }
}
