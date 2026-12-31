using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Builder;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMExtractClaimsPromptBuilderTests
{
    [Fact]
    public void Build_WithoutInquiries_UsesInitialAnswerAsAnswerWithoutContext()
    {
        var prompt = LLMExtractClaimsPromptBuilder.Build(new VSExtractClaimsRequest
        {
            Question = "Wo wohnst du?",
            InitialAnswer = "In Berlin, seit 2019."
        });

        Assert.Equal("Wo wohnst du?", prompt.Question);
        Assert.Equal("In Berlin, seit 2019.", prompt.Answer);
        Assert.Null(prompt.InitialAnswer);
        Assert.Null(prompt.EarlierInquiries);
        Assert.Null(prompt.Inquiry);
    }

    [Fact]
    public void Build_WithInquiries_UsesLatestAnswerAsAnswerAndEarlierContent()
    {
        var prompt = LLMExtractClaimsPromptBuilder.Build(new VSExtractClaimsRequest
        {
            Question = "Wo wohnst du?",
            InitialAnswer = "In Berlin, seit 2019.",
            Inquiries =
            [
                new VSInquiryModel { Inquiry = "Was arbeitest du?", UserAnswer = "Lehrer." },
                new VSInquiryModel { Inquiry = "Und davor?", UserAnswer = "Hamburg." }
            ]
        });

        Assert.Equal("Hamburg.", prompt.Answer);
        Assert.Equal("Und davor?", prompt.Inquiry);
        Assert.Equal("In Berlin, seit 2019.", prompt.InitialAnswer);
        var earlier = Assert.Single(prompt.EarlierInquiries!);
        Assert.Equal("Was arbeitest du?", earlier.Inquiry);
        Assert.Equal("Lehrer.", earlier.UserAnswer);
    }
}
