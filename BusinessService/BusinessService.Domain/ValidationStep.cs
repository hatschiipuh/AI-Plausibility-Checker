using System;

namespace BusinessService.Domain;

public sealed class ValidationStep
{
    public Guid Id { get; set; }

    public Guid ValidationId { get; set; }
    public Validation Validation { get; set; } = null!;

    public DateTime CreatedAt { get; set; }
    public string Inquiry { get; set; } = string.Empty;
    public string UserAnswer { get; set; } = string.Empty;
    public double? Score { get; set; }
    public string? AiExplanation { get; set; }
    public bool IsFinal { get; set; }
}
