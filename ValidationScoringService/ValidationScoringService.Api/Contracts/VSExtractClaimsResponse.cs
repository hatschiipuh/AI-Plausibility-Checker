namespace ValidationScoringService.Api.Contracts;

public sealed class VSExtractClaimsResponse
{
    public List<VSExtractedClaim> Claims { get; set; } = [];
}
