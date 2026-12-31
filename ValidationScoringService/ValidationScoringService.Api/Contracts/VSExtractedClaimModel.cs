namespace ValidationScoringService.Api.Contracts;

public sealed class VSExtractedClaimModel
{
    public VSClaimCategory Category { get; set; }
    public VSClaimSubject Subject { get; set; }
    public string Text { get; set; } = string.Empty;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
}
