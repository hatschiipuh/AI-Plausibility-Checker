using System.Text.Json.Serialization;

namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMValidationPromptInput
{
    public string Question { get; init; } = string.Empty;
    public string InitialAnswer { get; init; } = string.Empty;
    public List<LLMValidationPromptInquiry> Inquiries { get; init; } = new List<LLMValidationPromptInquiry>();
    public int MaximumFollowUpQuestions { get; init; }
    public int FollowUpQuestionsAsked { get; init; }
    public int RemainingFollowUpQuestions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LLMClaimContextPrompt>? ClaimContexts { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LLMSourceAnswerPrompt>? SourceAnswers { get; init; }
}