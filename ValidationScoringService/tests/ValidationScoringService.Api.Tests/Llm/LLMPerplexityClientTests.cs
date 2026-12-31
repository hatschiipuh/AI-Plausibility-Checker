using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Tests.TestData;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMPerplexityClientTests
{
    [Fact]
    public async Task EvaluateStepAsync_PostsToAgentEndpointAndParsesResponse()
    {
        const string responseBody = """
            {
                "output": [
                    {
                    "type": "message",
                    "role": "assistant",
                    "content": [
                        {
                        "type": "output_text",
                        "text": "{\"score\":0.8,\"explanation\":\"The answer is detailed.\",\"isFinal\":true,\"nextInquiry\":null}"
                        }
                    ]
                    }
                ]
            }
            """;

        var handler = new Mock<HttpMessageHandler>(MockBehavior.Loose);
        handler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    responseBody,
                    Encoding.UTF8,
                    "application/json")
            });

        using var httpClient = new HttpClient(handler.Object)
        {
            BaseAddress = new Uri("https://api.perplexity.ai")
        };

        var settings = Options.Create(new PerplexitySettings
        {
            ApiKey = "test-key",
            BaseUrl = "https://api.perplexity.ai",
            Model = "perplexity/sonar"
        });

        var client = new LLMPerplexityClient(httpClient, settings, NullLogger<LLMPerplexityClient>.Instance);

        var result = await client.EvaluateStepAsync(
            AiScoreStepRequestBuilder.CreateValidRequest(),
            CancellationToken.None);

        Assert.Equal(0.8, result.Score);
        Assert.Equal("The answer is detailed.", result.Explanation);
        Assert.True(result.IsFinal);
        Assert.Null(result.NextInquiry);

        handler
            .Protected()
            .Verify(
                "SendAsync",
                Times.Once(),
                ItExpr.Is<HttpRequestMessage>(request =>
                    request.Method == HttpMethod.Post
                    && request.RequestUri == new Uri("https://api.perplexity.ai/v1/agent")),
                ItExpr.IsAny<CancellationToken>());
    }

    [Fact]
    public async Task EvaluateStepAsync_ParsesPairJudgments()
    {
        var candidateId = Guid.NewGuid();
        var client = CreateClient(AgentResponse(
            $$"""{"score":0.4,"explanation":"Contradiction.","isFinal":false,"nextInquiry":"Why?","pairJudgments":[{"newClaimIndex":0,"candidateId":"{{candidateId}}","verdict":"contradicts"}]}"""));

        var result = await client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None);

        var judgment = Assert.Single(result.PairJudgments!);
        Assert.Equal(0, judgment.NewClaimIndex);
        Assert.Equal(candidateId, judgment.CandidateId);
        Assert.Equal("contradicts", judgment.Verdict);
    }

    [Fact]
    public async Task ExtractClaimsAsync_ParsesValidResponse()
    {
        var client = CreateClient(AgentResponse(
            """{"claims":[{"category":"Location","subject":"Self","text":"The user lives in Berlin.","validFrom":"2019-01-01","validTo":null}]}"""));

        var response = await client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None);

        var claim = Assert.Single(response.Claims);
        Assert.Equal(VSClaimCategory.Location, claim.Category);
        Assert.Equal(VSClaimSubject.Self, claim.Subject);
        Assert.Equal("The user lives in Berlin.", claim.Text);
        Assert.Equal(new DateOnly(2019, 1, 1), claim.ValidFrom);
        Assert.Null(claim.ValidTo);
    }

    [Fact]
    public async Task ExtractClaimsAsync_RemovesCodeFences()
    {
        var client = CreateClient(AgentResponse(
            "```json\n{\"claims\":[{\"category\":\"Occupation\",\"subject\":\"Self\",\"text\":\"The user is an electrician.\",\"validFrom\":null,\"validTo\":null}]}\n```"));

        var response = await client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None);

        Assert.Equal("The user is an electrician.", Assert.Single(response.Claims).Text);
    }

    [Fact]
    public async Task ExtractClaimsAsync_WithEmptyClaimList_ReturnsEmptyResponse()
    {
        var client = CreateClient(AgentResponse("""{"claims":[]}"""));

        var response = await client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None);

        Assert.Empty(response.Claims);
    }

    [Fact]
    public async Task ExtractClaimsAsync_WithoutContent_Throws()
    {
        var client = CreateClient("""{"output":[]}""");

        await Assert.ThrowsAsync<LLMResponseException>(() =>
            client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task ExtractClaimsAsync_WithInvalidJson_Throws()
    {
        var client = CreateClient(AgentResponse("{\"claims\":[{\"category\":"));

        await Assert.ThrowsAsync<LLMResponseException>(() =>
            client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task ExtractClaimsAsync_WithoutClaimList_Throws()
    {
        var client = CreateClient(AgentResponse("""{"items":[]}"""));

        await Assert.ThrowsAsync<LLMResponseException>(() =>
            client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task ExtractClaimsAsync_WithHttpError_Throws()
    {
        var client = CreateClient("""{"error":"rate limited"}""", HttpStatusCode.TooManyRequests);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task ExtractClaimsAsync_DiscardsInvalidClaimsAndLogsCount()
    {
        var logger = new Mock<ILogger<LLMPerplexityClient>>();
        var client = CreateClient(AgentResponse(
            """{"claims":[{"category":"Unknown","subject":"Self","text":"Invalid.","validFrom":null,"validTo":null},{"category":"Habit","subject":"Self","text":"The user cycles to work.","validFrom":null,"validTo":null}]}"""),
            logger: logger.Object);

        var response = await client.ExtractClaimsAsync(ExtractionRequest(), CancellationToken.None);

        Assert.Equal("The user cycles to work.", Assert.Single(response.Claims).Text);
        logger.Verify(value => value.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    private static VSExtractClaimsRequest ExtractionRequest() => new()
    {
        Question = "Wo wohnst du?",
        InitialAnswer = "Ich wohne seit 2019 in Berlin."
    };

    private static string AgentResponse(string text) => JsonSerializer.Serialize(new
    {
        output = new[]
        {
            new
            {
                type = "message",
                role = "assistant",
                content = new[] { new { type = "output_text", text } }
            }
        }
    });

    private static LLMPerplexityClient CreateClient(
        string responseBody, HttpStatusCode statusCode = HttpStatusCode.OK, ILogger<LLMPerplexityClient>? logger = null)
    {
        var handler = new Mock<HttpMessageHandler>(MockBehavior.Loose);
        handler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            });

        var httpClient = new HttpClient(handler.Object) { BaseAddress = new Uri("https://api.perplexity.ai") };
        var settings = Options.Create(new PerplexitySettings
        {
            ApiKey = "test-key",
            BaseUrl = "https://api.perplexity.ai",
            Model = "perplexity/sonar"
        });

        return new LLMPerplexityClient(httpClient, settings, logger ?? NullLogger<LLMPerplexityClient>.Instance);
    }
}
