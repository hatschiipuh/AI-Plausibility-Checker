using System.Text.Json;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm;

public static class LLMValidationPerplexityPromptToAgentRequestMapper
{
    public static PerplexityAgentRequest Map(
        string model,
        int maxOutputTokens,
        LLMValidationPerplexitySonarPrompt prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(prompt);

        var hasClaims = prompt.ValidationPrompt.Input.ClaimContexts is { Count: > 0 };
        var sections = new List<string>
        {
            LLMValidationPerplexitySonarPrompt.SYSTEMTASK,
            LLMValidationPerplexitySonarPrompt.QUESTIONBUDGET,
            hasClaims
                ? LLMValidationPerplexitySonarPrompt.OUTPUT
                    + Environment.NewLine
                    + LLMValidationPerplexitySonarPrompt.OUTPUTPAIRJUDGMENTS
                : LLMValidationPerplexitySonarPrompt.OUTPUT
        };
        if (hasClaims)
        {
            sections.Add(LLMValidationPerplexitySonarPrompt.PAIRJUDGMENTRULES);
        }

        sections.AddRange(LLMValidationPerplexitySonarPrompt.HINTS);
        var instructions = string.Join(Environment.NewLine + Environment.NewLine, sections);

        return new PerplexityAgentRequest
        {
            Model = model,
            Instructions = instructions,
            Stream = false,
            MaxOutputTokens = maxOutputTokens,
            ResponseFormat = PerplexityResponseFormatFactory.CreateValidationResult(hasClaims),
            Input =
            [
                new PerplexityAgentInput
                {
                    Type = "message",
                    Role = LLMValidationPerplexitySonarPrompt.USERROLE,
                    Content = JsonSerializer.Serialize(prompt.ValidationPrompt)
                }
            ]
        };
    }
}