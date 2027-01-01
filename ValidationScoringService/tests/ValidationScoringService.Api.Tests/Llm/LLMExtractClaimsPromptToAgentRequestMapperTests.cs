using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMExtractClaimsPromptToAgentRequestMapperTests
{
    [Fact]
    public void Map_DoesNotRequestQuotesFromModel()
    {
        var request = LLMExtractClaimsPromptToAgentRequestMapper.Map("model", 4_000, new LLMExtractClaimsPrompt
        {
            Question = "Where do you live?",
            Answer = "Ich wohne in Berlin."
        });

        Assert.DoesNotContain("Quote", request.Instructions);
        Assert.DoesNotContain("quote", request.ResponseFormat!.JsonSchema!.Schema.GetRawText());
    }

    [Fact]
    public void Map_RestrictsClaimsToAnswerAndContextToReferences()
    {
        var request = LLMExtractClaimsPromptToAgentRequestMapper.Map("model", 4_000, new LLMExtractClaimsPrompt
        {
            Question = "Wo wohnst du?",
            InitialAnswer = "In Berlin, seit 2019.",
            Inquiry = "Und davor?",
            Answer = "Hamburg."
        });

        Assert.Contains("only from Answer", request.Instructions);
        Assert.Contains("Never extract a claim that is", request.Instructions);
        var content = Assert.Single(request.Input).Content;
        Assert.Contains("\"InitialAnswer\":\"In Berlin, seit 2019.\"", content);
        Assert.DoesNotContain("EarlierInquiries", content);
    }
}
