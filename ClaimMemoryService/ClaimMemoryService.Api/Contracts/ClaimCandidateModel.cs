using ClaimMemoryService.Domain;

namespace ClaimMemoryService.Api.Contracts;

public sealed class ClaimCandidateModel
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public Guid CreatedInStepId { get; set; }
    public ClaimCategory Category { get; set; }
    public ClaimSubject Subject { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public DateTime LastConfirmedAt { get; set; }
    public double Similarity { get; set; }
}
