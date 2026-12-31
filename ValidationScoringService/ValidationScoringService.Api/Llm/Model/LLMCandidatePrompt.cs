namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMCandidatePrompt
{
    public Guid Id { get; init; }
    public string Category { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public Guid SourceAnswerId { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidTo { get; init; }
    public DateTime LastConfirmedAt { get; init; }
}
