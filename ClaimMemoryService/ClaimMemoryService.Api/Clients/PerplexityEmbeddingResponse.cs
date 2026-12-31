using System.Text.Json.Serialization;

namespace ClaimMemoryService.Api.Clients;

public sealed class PerplexityEmbeddingResponse
{
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("data")]
    public List<PerplexityEmbeddingItem>? Data { get; set; }
}
