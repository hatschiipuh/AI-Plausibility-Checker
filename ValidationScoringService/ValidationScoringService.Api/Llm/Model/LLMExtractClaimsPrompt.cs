using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMExtractClaimsPrompt
{
    public string Question { get; init; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InitialAnswer { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LLMValidationPromptInquiry>? EarlierInquiries { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Inquiry { get; init; }

    public string Answer { get; init; } = string.Empty;
    public DateOnly CurrentDateUtc { get; init; }
}
