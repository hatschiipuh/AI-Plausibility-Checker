namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMValidationPromptInquiry
{
    public string Inquiry { get; init; } = string.Empty;
    public string UserAnswer { get; init; } = string.Empty;
}