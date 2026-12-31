using System.Text.Json.Serialization;

namespace ClaimMemoryService.Api.Clients;

public sealed class PerplexityEmbeddingRequest
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("input")]
    public IReadOnlyList<string> Input { get; set; } = [];

    [JsonPropertyName("input_type")]
    public string InputType { get; set; } = string.Empty;

    [JsonPropertyName("encoding_format")]
    public string EncodingFormat { get; set; } = "base64_int8";
}
