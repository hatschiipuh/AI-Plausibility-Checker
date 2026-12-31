using System.Text.Json.Serialization;

namespace ClaimMemoryService.Api.Clients;

public sealed class PerplexityEmbeddingItem
{
    [JsonPropertyName("index")]
    public int? Index { get; set; }

    [JsonPropertyName("embedding")]
    public string? Embedding { get; set; }
}
