using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm;

public sealed class PerplexityAgentIncompleteDetails
{
    // For example "max_output_tokens".
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }
}
