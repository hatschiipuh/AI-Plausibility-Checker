using System.Text.Json;
using ValidationScoringService.Api.Contracts;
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
        Assert.Contains(LLMValidationPerplexitySonarPrompt.SYSTEMTASK, request.Instructions);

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

        Assert.Contains(LLMValidationPerplexitySonarPrompt.QUESTIONBUDGET, request.Instructions);
        Assert.Contains(LLMValidationPerplexitySonarPrompt.OUTPUT, request.Instructions);
        Assert.DoesNotContain("pairJudgments", request.Instructions);
        Assert.DoesNotContain("pairJudgments", request.ResponseFormat!.JsonSchema!.Schema.GetRawText());
        Assert.All(LLMValidationPerplexitySonarPrompt.HINTS, hint => Assert.Contains(hint, request.Instructions));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_DescribesEveryFieldOfTheSchemaExactlyOnce(bool withClaims)
    {
        var request = Map(withClaims);

        var schema = request.ResponseFormat!.JsonSchema.Schema;
        var fields = schema.GetProperty("properties").EnumerateObject().Select(property => property.Name).ToList();
        Assert.Equal(withClaims, fields.Contains("pairJudgments"));
        Assert.All(fields, field => Assert.Single(Occurrences(request.Instructions, $"- {field}:")));

        if (withClaims)
        {
            var judgmentFields = schema.GetProperty("properties").GetProperty("pairJudgments").GetProperty("items")
                .GetProperty("properties").EnumerateObject().Select(property => property.Name);
            Assert.All(judgmentFields, field => Assert.Contains(field, request.Instructions));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_NamesTheOutputOnlyWithTheFieldNamesOfTheSchema(bool withClaims)
    {
        var request = Map(withClaims);

        // Names of the response contract and of C# properties differ from the schema and would contradict it.
        Assert.All(
            new[] { "AiExplanation", "IsFinal", "NextInquiry", "PairJudgments", "OutputDefinition", "OUTPUTSHAPE" },
            name => Assert.DoesNotContain(name, request.Instructions, StringComparison.Ordinal));

        // The user message carries the input and its description, but no second definition of the output.
        using var message = JsonDocument.Parse(Assert.Single(request.Input).Content);
        Assert.Equal(
            ["Descriptor", "Input"],
            message.RootElement.EnumerateObject().Select(property => property.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_SendsNoFormattingOfTheSourceCode(bool withClaims)
    {
        var request = Map(withClaims);

        var lines = request.Instructions.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        Assert.All(lines, line => Assert.Equal(line.Trim(), line));
        Assert.False(string.IsNullOrWhiteSpace(lines[0]));
        Assert.All(LLMValidationPerplexitySonarPrompt.HINTS, hint =>
        {
            Assert.Equal(hint.Trim(), hint);
            Assert.False(hint.StartsWith('"') || hint.EndsWith('"'));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Map_AsksForPlausibilityInsteadOfTruth(bool withClaims)
    {
        var request = Map(withClaims);

        var score = Assert.Single(request.Instructions.Split('\n'), line => line.StartsWith("- score:", StringComparison.Ordinal));
        Assert.Contains("0.0 means implausible", score);
        Assert.Contains("1.0 means highly plausible", score);
        Assert.Contains("never state or imply that the user is lying or telling the truth", request.Instructions);

        // The output has one score. Terms of another scale would leave its direction open.
        Assert.All(
            new[] { "a lie", "truth.", "credib", "risk" },
            term => Assert.DoesNotContain(term, score + LLMValidationPerplexitySonarPrompt.PAIRJUDGMENTRULES
                + string.Concat(LLMValidationPerplexitySonarPrompt.HINTS), StringComparison.OrdinalIgnoreCase));
    }

    private static PerplexityAgentRequest Map(bool withClaims)
    {
        var request = AiScoreStepRequestBuilder.CreateValidRequest();
        if (withClaims)
        {
            var sourceAnswerId = Guid.NewGuid();
            request.SourceAnswers =
                [new VSSourceAnswerModel { Id = sourceAnswerId, Inquiry = "Where do you live?", Answer = "In Munich." }];
            request.NewClaims =
            [
                new VSExtractedClaimModel
                {
                    Category = VSClaimCategory.Location,
                    Subject = VSClaimSubject.Self,
                    Text = "The user lives in Berlin."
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
                            Id = Guid.NewGuid(),
                            Category = VSClaimCategory.Location,
                            Subject = VSClaimSubject.Self,
                            Text = "The user lives in Munich.",
                            SourceAnswerId = sourceAnswerId,
                            Similarity = 0.7
                        }
                    ]
                }
            ];
        }

        return LLMValidationPerplexityPromptToAgentRequestMapper.Map(
            "perplexity/sonar", 4_000, LLMValidationPerplexitySonarPromptBuilder.Build(request));
    }

    private static IEnumerable<int> Occurrences(string text, string value)
    {
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            yield return index;
        }
    }
}
