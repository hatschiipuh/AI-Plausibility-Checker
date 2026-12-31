using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm;

public sealed class PerplexityAgentResponse
{
    [JsonPropertyName("output")]
    public IEnumerable<PerplexityAgentOutput>? Output { get; init; }
}
