namespace ValidationScoringService.Api.Contracts;

public sealed class VSExtractClaimsResponse
{
    public List<VSExtractedClaimModel> Claims { get; set; } = [];
}
