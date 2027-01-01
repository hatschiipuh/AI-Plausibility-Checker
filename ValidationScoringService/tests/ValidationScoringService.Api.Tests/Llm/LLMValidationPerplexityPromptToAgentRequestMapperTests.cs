using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Builder;
using ValidationScoringService.Api.Llm.Model;
using ValidationScoringService.Api.Tests.TestData;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMValidationPerplexityPromptToAgentRequestMapperTests
{
    [Fact]
    public void Map_CreatesAgentRequestWithStructuredResponseFormat()
    {
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(
            AiScoreStepRequestBuilder.CreateValidRequest());

        var request = LLMValidationPerplexityPromptToAgentRequestMapper.Map(
            "perplexity/sonar",
            4_000,
            prompt);

        Assert.Equal("perplexity/sonar", request.Model);
        Assert.False(request.Stream);
        Assert.Equal(4_000, request.MaxOutputTokens);
        Assert.Contains("Return valid JSON only.", request.Instructions);

        var input = Assert.Single(request.Input);
        Assert.Equal("message", input.Type);
        Assert.Equal("user", input.Role);
        Assert.Contains("Question", input.Content);

        Assert.NotNull(request.ResponseFormat);
        Assert.Equal("json_schema", request.ResponseFormat!.Type);
        Assert.Equal(
            "ValidationResult",
            request.ResponseFormat.JsonSchema.SchemaIdentifier);
    }

    [Fact]
    public void Map_WithoutClaims_UsesShapeWithoutPairJudgments()
    {
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(AiScoreStepRequestBuilder.CreateValidRequest());

        var request = LLMValidationPerplexityPromptToAgentRequestMapper.Map("perplexity/sonar", 4_000, prompt);

        Assert.Contains(LLMValidationPerplexitySonarPrompt.OUTPUTRULES, request.Instructions);
        Assert.Contains(LLMValidationPerplexitySonarPrompt.OUTPUTSHAPE, request.Instructions);
        Assert.DoesNotContain("pairJudgments", request.Instructions);
        Assert.DoesNotContain("pairJudgments", request.ResponseFormat!.JsonSchema!.Schema.GetRawText());
        Assert.All(LLMValidationPerplexitySonarPrompt.HINTS, hint => Assert.Contains(hint, request.Instructions));
    }
}
