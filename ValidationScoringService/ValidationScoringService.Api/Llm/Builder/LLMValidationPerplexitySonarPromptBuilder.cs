using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm.Builder;

public sealed class LLMValidationPerplexitySonarPromptBuilder
{
    public static LLMValidationPerplexitySonarPrompt Build(VSScoreStepRequest request)
    {
        var prompt = new LLMValidationPerplexitySonarPrompt
        {
            ValidationPrompt = LLMValidationPromptBuilder.Build(request),
        };

        return prompt;
    }
}

