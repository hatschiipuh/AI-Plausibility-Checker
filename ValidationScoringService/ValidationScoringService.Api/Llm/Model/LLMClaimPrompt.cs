namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMClaimPrompt
{
    public string Category { get; init; } = string.Empty;
    public string Subject { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidTo { get; init; }
}
