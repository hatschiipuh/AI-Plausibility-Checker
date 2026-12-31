namespace ValidationScoringService.Api.Contracts;

public sealed class VSClaimJudgmentModel
{
    public int NewClaimIndex { get; set; }
    public Guid CandidateId { get; set; }
    public VSClaimVerdict Verdict { get; set; }
}
