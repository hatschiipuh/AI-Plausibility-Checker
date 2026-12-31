namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMClaimJudgment
{
    public int? NewClaimIndex { get; set; }
    public Guid? CandidateId { get; set; }
    public string? Verdict { get; set; }
}
