namespace ClaimMemoryService.Domain;

public sealed class Claim
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? CreatedInValidationId { get; set; }
    public Guid CreatedInStepId { get; set; }
    public ClaimCategory Category { get; set; }
    public ClaimSubject Subject { get; set; }
    public string Text { get; set; } = string.Empty;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastConfirmedAt { get; set; }
    public ClaimStatus Status { get; set; }
    public byte[] Embedding { get; set; } = [];
    public string EmbeddingModel { get; set; } = string.Empty;
    public Guid? SupersedesClaimId { get; set; }
    public DateOnly? PreviousValidTo { get; set; }
    public ClaimStatus? PreviousStatus { get; set; }
}
