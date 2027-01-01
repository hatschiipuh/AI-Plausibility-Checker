using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using Polly.CircuitBreaker;
using Polly.Timeout;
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
    public async Task EvaluateStepAsync_SendsTheOutputTokenLimit()
    {
        string? requestBody = null;
        var client = CreateClient(
            _ => JsonResponse(AgentResponse("""{"score":0.8,"explanation":"Fine.","isFinal":true,"nextInquiry":null}""")),
            body => requestBody = body);

        await client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None);

        using var document = JsonDocument.Parse(requestBody!);
        Assert.Equal(1_234, document.RootElement.GetProperty("max_output_tokens").GetInt32());
    }

    [Theory]
    [InlineData("""{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output":[]}""")]
    [InlineData("""{"status":"failed","error":{"code":"server_error","type":"error"},"output":[]}""")]
    public async Task EvaluateStepAsync_RejectsResponseThatIsNotCompleted(string responseBody)
    {
        var client = CreateClient(responseBody);

        var exception = await Assert.ThrowsAsync<LLMResponseException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None));

        Assert.Contains("status", exception.Message);
    }

    [Fact]
    public async Task EvaluateStepAsync_AcceptsCompletedStatus()
    {
        var client = CreateClient(
            """{"status":"completed","output":[{"type":"message","role":"assistant","content":[{"type":"output_text","text":"{\"score\":0.8,\"explanation\":\"Fine.\",\"isFinal\":true,\"nextInquiry\":null}"}]}]}""");

        var result = await client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None);

        Assert.Equal(0.8, result.Score);
    }

    [Fact]
    public async Task EvaluateStepAsync_RejectsBodyThatIsNotJson()
    {
        var client = CreateClient("<html>Bad gateway</html>");

        await Assert.ThrowsAsync<LLMResponseException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task EvaluateStepAsync_ReportsPipelineTimeoutAsTimeout()
    {
        var client = CreateClient(_ => throw new TimeoutRejectedException("attempt timed out"));

        await Assert.ThrowsAsync<TimeoutException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task EvaluateStepAsync_ReportsHttpClientTimeoutAsTimeout()
    {
        var client = CreateClient(_ => throw new TaskCanceledException("timeout", new TimeoutException()));

        await Assert.ThrowsAsync<TimeoutException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None));
    }

    [Fact]
    public async Task EvaluateStepAsync_DoesNotReportCancellationByTheCallerAsTimeout()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var client = CreateClient(_ => throw new OperationCanceledException(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), cancellation.Token));
    }

    [Fact]
    public async Task EvaluateStepAsync_ReportsOpenCircuitAsProviderFailure()
    {
        var client = CreateClient(_ => throw new BrokenCircuitException("circuit is open"));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.EvaluateStepAsync(AiScoreStepRequestBuilder.CreateValidRequest(), CancellationToken.None));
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
        string responseBody, HttpStatusCode statusCode = HttpStatusCode.OK, ILogger<LLMPerplexityClient>? logger = null) =>
        CreateClient(_ => JsonResponse(responseBody, statusCode), logger: logger);

    private static LLMPerplexityClient CreateClient(
        Func<HttpRequestMessage, HttpResponseMessage> respond,
        Action<string>? captureRequestBody = null,
        ILogger<LLMPerplexityClient>? logger = null)
    {
        var handler = new Mock<HttpMessageHandler>(MockBehavior.Loose);
        handler
            .Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (request, cancellationToken) =>
            {
                captureRequestBody?.Invoke(await request.Content!.ReadAsStringAsync(cancellationToken));
                return respond(request);
            });

        var httpClient = new HttpClient(handler.Object) { BaseAddress = new Uri("https://api.perplexity.ai") };
        var settings = Options.Create(new PerplexitySettings
        {
            ApiKey = "test-key",
            BaseUrl = "https://api.perplexity.ai",
            Model = "perplexity/sonar",
            MaxOutputTokens = 1_234
        });

        return new LLMPerplexityClient(httpClient, settings, logger ?? NullLogger<LLMPerplexityClient>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string body, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
