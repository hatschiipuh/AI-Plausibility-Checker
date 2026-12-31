using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMValidationOutputDefinition
{
    public double Score { get; init; } = 0.0;
    public string Explanation { get; init; } = string.Empty;
    public bool IsFinal { get; init; }
    public string? NextInquiry { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LLMClaimJudgment>? PairJudgments { get; init; }
}