using System;

namespace BusinessService.Domain;

public sealed class ValidationStep
{
    public Guid Id { get; set; }

    public Guid ValidationId { get; set; }
    public Validation Validation { get; set; } = null!;

    // Position of the step within its validation, starting at 1 for the initial step.
    public int Sequence { get; set; }

    public DateTime CreatedAt { get; set; }
    public string Inquiry { get; set; } = string.Empty;

    // Null while a follow-up inquiry is still waiting for the user's answer.
    public string? UserAnswer { get; set; }
    public double? Score { get; set; }
    public string? AiExplanation { get; set; }
    public bool IsFinal { get; set; }
}
