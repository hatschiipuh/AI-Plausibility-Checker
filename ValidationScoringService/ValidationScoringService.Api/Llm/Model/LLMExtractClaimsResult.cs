namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMExtractClaimsResult
{
    public List<LLMExtractedClaim>? Claims { get; set; }
}
