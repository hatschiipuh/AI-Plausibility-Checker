namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMClaimContextPrompt
{
    public int NewClaimIndex { get; init; }
    public LLMClaimPrompt NewClaim { get; init; } = new();
    public List<LLMCandidatePrompt> Candidates { get; init; } = [];
}
