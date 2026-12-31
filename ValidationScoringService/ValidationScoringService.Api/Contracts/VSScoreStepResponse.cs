namespace ValidationScoringService.Api.Contracts;

public sealed class VSScoreStepResponse
{
    public double Score { get; set; }
    public string AiExplanation { get; set; } = string.Empty;
    public bool IsFinal { get; set; }
    public string? NextInquiry { get; set; }
    public List<VSClaimJudgmentModel> PairJudgments { get; set; } = [];
}
