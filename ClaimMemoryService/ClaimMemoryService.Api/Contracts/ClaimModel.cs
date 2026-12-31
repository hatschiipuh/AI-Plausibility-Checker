using ClaimMemoryService.Domain;

namespace ClaimMemoryService.Api.Contracts;

public sealed class ClaimModel
{
    public ClaimCategory Category { get; set; }
    public ClaimSubject Subject { get; set; }
    public string Text { get; set; } = string.Empty;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public Guid? CreatedInValidationId { get; set; }
    public Guid CreatedInStepId { get; set; }
}
