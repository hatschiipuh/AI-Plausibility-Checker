using System.Text.Json;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm;

public static class LLMExtractClaimsPromptToAgentRequestMapper
{
    public static PerplexityAgentRequest Map(string model, int maxOutputTokens, LLMExtractClaimsPrompt prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentNullException.ThrowIfNull(prompt);

        return new PerplexityAgentRequest
        {
            Model = model,
            Instructions = LLMExtractClaimsPerplexitySonarPrompt.SYSTEMTASK,
            Stream = false,
            MaxOutputTokens = maxOutputTokens,
            ResponseFormat = PerplexityResponseFormatFactory.CreateClaimExtractionResult(),
            Input =
            [
                new PerplexityAgentInput
                {
                    Type = "message",
                    Role = "user",
                    Content = JsonSerializer.Serialize(prompt)
                }
            ]
        };
    }
}
