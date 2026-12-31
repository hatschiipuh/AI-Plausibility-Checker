namespace ValidationScoringService.Api.Contracts;

public class VSScoreStepResponse
{
    public double Score { get; set; }
    public string AiExplanation { get; set; } = string.Empty;
    public bool IsFinal { get; set; }
    public string? NextInquiry { get; set; }
    public List<VSClaimJudgment> PairJudgments { get; set; } = [];
}
