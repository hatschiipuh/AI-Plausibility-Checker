using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm;

public sealed class PerplexityAgentResponse
{
    [JsonPropertyName("output")]
    public IEnumerable<PerplexityAgentOutput>? Output { get; init; }

    // "completed" for a usable response. Other values are "failed", "incomplete", "in_progress", "queued", and "cancelled".
    [JsonPropertyName("status")]
    public string? Status { get; init; }

    [JsonPropertyName("incomplete_details")]
    public PerplexityAgentIncompleteDetails? IncompleteDetails { get; init; }

    [JsonPropertyName("error")]
    public PerplexityAgentError? Error { get; init; }
}
