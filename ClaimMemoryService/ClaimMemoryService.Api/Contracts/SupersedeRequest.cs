namespace ClaimMemoryService.Api.Contracts;

public sealed class SupersedeRequest
{
    public Guid ExistingClaimId { get; set; }
    public ClaimModel Claim { get; set; } = new();
}
