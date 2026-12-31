namespace ValidationScoringService.Api.Contracts;

public sealed class VSClaimJudgment
{
    public int NewClaimIndex { get; set; }
    public Guid CandidateId { get; set; }
    public VSClaimVerdict Verdict { get; set; }
}
