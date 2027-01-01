using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Builder;
using ValidationScoringService.Api.Llm.Model;
using ValidationScoringService.Api.Managers;
using ValidationScoringService.Api.Tests.TestData;

namespace ValidationScoringService.Api.Tests.Managers;

public sealed class ClaimScoringTests
{
    [Fact]
    public async Task ConflictingOrUnknownPairJudgmentsAreNotReturned()
    {
        var candidateId = Guid.NewGuid();
        var request = RequestWithCandidate(candidateId);
        var client = new Mock<ILLMClient>();
        client.Setup(value => value.EvaluateStepAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LLMResultModel
            {
                Score = 0.5,
                Explanation = "Assessment.",
                IsFinal = true,
                PairJudgments =
                [
                    new() { NewClaimIndex = 0, CandidateId = candidateId, Verdict = "same" },
                    new() { NewClaimIndex = 0, CandidateId = candidateId, Verdict = "contradicts" },
                    new() { NewClaimIndex = 0, CandidateId = Guid.NewGuid(), Verdict = "same" }
                ]
            });

        var response = await new ValidationScoringManager(client.Object, NullLogger<ValidationScoringManager>.Instance).ScoreStepAsync(request, CancellationToken.None);
        Assert.Empty(response.PairJudgments);
    }

    [Fact]
    public async Task MissingPairJudgmentIsLogged()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        var logger = new Mock<ILogger<ValidationScoringManager>>();
        var client = new Mock<ILLMClient>();
        client.Setup(value => value.EvaluateStepAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LLMResultModel { Score = 0.5, Explanation = "Assessment.", IsFinal = true, PairJudgments = [] });

        var response = await new ValidationScoringManager(client.Object, logger.Object).ScoreStepAsync(request, CancellationToken.None);

        Assert.Empty(response.PairJudgments);
        VerifyWarnings(logger, Times.Once());
    }

    [Fact]
    public async Task CompletePairJudgmentsAreNotLogged()
    {
        var candidateId = Guid.NewGuid();
        var request = RequestWithCandidate(candidateId);
        var logger = new Mock<ILogger<ValidationScoringManager>>();
        var client = new Mock<ILLMClient>();
        client.Setup(value => value.EvaluateStepAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LLMResultModel
            {
                Score = 0.5,
                Explanation = "Assessment.",
                IsFinal = true,
                PairJudgments = [new() { NewClaimIndex = 0, CandidateId = candidateId, Verdict = "unrelated" }]
            });

        var response = await new ValidationScoringManager(client.Object, logger.Object).ScoreStepAsync(request, CancellationToken.None);

        Assert.Single(response.PairJudgments);
        VerifyWarnings(logger, Times.Never());
    }

    [Fact]
    public void PromptWithClaimsUsesNamedPairJudgmentSections()
    {
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(RequestWithCandidate(Guid.NewGuid()));

        var mapped = LLMValidationPerplexityPromptToAgentRequestMapper.Map("perplexity/sonar", 4_000, prompt);

        Assert.Contains(LLMValidationPerplexitySonarPrompt.OUTPUTRULES, mapped.Instructions);
        Assert.Contains(LLMValidationPerplexitySonarPrompt.OUTPUTSHAPEWITHPAIRJUDGMENTS, mapped.Instructions);
        Assert.Contains(LLMValidationPerplexitySonarPrompt.PAIRJUDGMENTRULES, mapped.Instructions);
        Assert.DoesNotContain(LLMValidationPerplexitySonarPrompt.OUTPUTSHAPE, mapped.Instructions);
        Assert.All(LLMValidationPerplexitySonarPrompt.HINTS, hint => Assert.Contains(hint, mapped.Instructions));
        Assert.Contains("pairJudgments", mapped.ResponseFormat!.JsonSchema!.Schema.GetRawText());
    }

    [Fact]
    public void CandidateSourceAnswerButNotSimilarityIsIncludedInPrompt()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(request);
        var mapped = LLMValidationPerplexityPromptToAgentRequestMapper.Map("perplexity/sonar", 4_000, prompt);
        var content = Assert.Single(mapped.Input).Content;
        Assert.DoesNotContain("Similarity", content);
        Assert.Contains("Ich habe in M\\u00FCnchen gewohnt.", content);
        Assert.Contains(request.SourceAnswers[0].Id.ToString(), content);
    }

    [Fact]
    public async Task CandidateWithUnknownSourceAnswerIsRejected()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        request.Candidates[0].Candidates[0].SourceAnswerId = Guid.NewGuid();

        await AssertRejectedAsync(request);
    }

    [Fact]
    public async Task UnreferencedSourceAnswerIsRejected()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        request.SourceAnswers.Add(new VSSourceAnswerModel { Id = Guid.NewGuid(), Inquiry = "Question?", Answer = "Unrelated answer." });

        await AssertRejectedAsync(request);
    }

    [Fact]
    public async Task SourceAnswersAboveBudgetAreRejected()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        request.SourceAnswers.Clear();
        request.Candidates[0].Candidates.Clear();
        for (var index = 0; index < 3; index++)
        {
            var id = Guid.NewGuid();
            request.SourceAnswers.Add(new VSSourceAnswerModel
            {
                Id = id,
                Answer = new string('a', ValidationInputLimits.MaximumUserAnswerCharacters)
            });
            request.Candidates[0].Candidates.Add(new VSClaimCandidateModel
            {
                Id = Guid.NewGuid(),
                Category = VSClaimCategory.Location,
                Subject = VSClaimSubject.Self,
                Text = "User lived in Munich",
                SourceAnswerId = id,
                Similarity = 0.5
            });
        }

        await AssertRejectedAsync(request);
    }

    [Fact]
    public async Task SourceAnswersWithoutNewClaimsAreRejected()
    {
        var request = AiScoreStepRequestBuilder.CreateValidRequest();
        request.SourceAnswers = [new VSSourceAnswerModel { Id = Guid.NewGuid(), Inquiry = "Question?", Answer = "Answer." }];

        await AssertRejectedAsync(request);
    }

    [Fact]
    public async Task SourceAnswerWithoutInquiryIsRejected()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        request.SourceAnswers[0].Inquiry = " ";

        await AssertRejectedAsync(request);
    }

    [Fact]
    public void SourceAnswerInquiryIsIncludedInPrompt()
    {
        var request = RequestWithCandidate(Guid.NewGuid());
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(request);
        var mapped = LLMValidationPerplexityPromptToAgentRequestMapper.Map("perplexity/sonar", 4_000, prompt);
        var content = Assert.Single(mapped.Input).Content;
        Assert.Contains("Wo hast du fr\\u00FCher gewohnt?", content);
        Assert.Contains("must never be presented as a quote", mapped.Instructions);
    }

    [Fact]
    public async Task ExtractionRejectsMissingInitialAnswer()
    {
        await AssertExtractionRejectedAsync(new VSExtractClaimsRequest { Question = "Question?", InitialAnswer = " " });
    }

    [Fact]
    public async Task ExtractionRejectsInquiryWithoutAnswer()
    {
        await AssertExtractionRejectedAsync(new VSExtractClaimsRequest
        {
            Question = "Question?",
            InitialAnswer = "Initial answer",
            Inquiries = [new VSInquiryModel { Inquiry = "And before?", UserAnswer = " " }]
        });
    }

    [Fact]
    public async Task ExtractionRejectsConversationAbovePromptLimit()
    {
        await AssertExtractionRejectedAsync(new VSExtractClaimsRequest
        {
            Question = "Question?",
            InitialAnswer = new string('a', ValidationInputLimits.MaximumInitialAnswerCharacters),
            Inquiries = Enumerable.Range(0, 5).Select(_ => new VSInquiryModel
            {
                Inquiry = "Inquiry?",
                UserAnswer = new string('b', ValidationInputLimits.MaximumUserAnswerCharacters)
            }).ToList()
        });
    }

    private static async Task AssertExtractionRejectedAsync(VSExtractClaimsRequest request)
    {
        var client = new Mock<ILLMClient>(MockBehavior.Strict);
        var manager = new ValidationScoringManager(client.Object, NullLogger<ValidationScoringManager>.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => manager.ExtractClaimsAsync(request, CancellationToken.None));
        client.VerifyNoOtherCalls();
    }

    private static void VerifyWarnings(Mock<ILogger<ValidationScoringManager>> logger, Times times) =>
        logger.Verify(value => value.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), times);

    private static async Task AssertRejectedAsync(VSScoreStepRequest request)
    {
        var client = new Mock<ILLMClient>(MockBehavior.Strict);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            new ValidationScoringManager(client.Object, NullLogger<ValidationScoringManager>.Instance).ScoreStepAsync(request, CancellationToken.None));
        client.VerifyNoOtherCalls();
    }

    private static VSScoreStepRequest RequestWithCandidate(Guid candidateId)
    {
        var sourceAnswerId = Guid.NewGuid();
        var request = AiScoreStepRequestBuilder.CreateValidRequest();
        request.SourceAnswers = [new VSSourceAnswerModel { Id = sourceAnswerId, Inquiry = "Wo hast du früher gewohnt?", Answer = "Ich habe in München gewohnt." }];
        request.NewClaims =
        [
            new VSExtractedClaimModel
            {
                Category = VSClaimCategory.Location,
                Subject = VSClaimSubject.Self,
                Text = "User lives in Berlin"
            }
        ];
        request.Candidates =
        [
            new VSClaimCandidatesModel
            {
                Candidates =
                [
                    new VSClaimCandidateModel
                    {
                        Id = candidateId,
                        Category = VSClaimCategory.Location,
                        Subject = VSClaimSubject.Self,
                        Text = "User lived in Munich",
                        SourceAnswerId = sourceAnswerId,
                        Similarity = 0.7
                    }
                ]
            }
        ];
        return request;
    }
}
