namespace ValidationScoringService.Api.Contracts;

public sealed class VSClaimCandidateModel
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public Guid SourceAnswerId { get; set; }
    public VSClaimCategory Category { get; set; }
    public VSClaimSubject Subject { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateTime LastConfirmedAt { get; set; }
    public double Similarity { get; set; }
}
