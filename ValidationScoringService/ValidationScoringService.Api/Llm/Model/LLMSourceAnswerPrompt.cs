namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMSourceAnswerPrompt
{
    public Guid Id { get; init; }
    public string Inquiry { get; init; } = string.Empty;
    public string Answer { get; init; } = string.Empty;
}
