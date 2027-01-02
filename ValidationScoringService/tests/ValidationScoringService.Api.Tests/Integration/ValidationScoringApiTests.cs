using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;

namespace ValidationScoringService.Api.Tests.Integration;

// Exercises the service boundaries: the HTTP API that BusinessService calls on one side, and the
// requests to the Perplexity Agent API on the other.
public sealed class ValidationScoringApiTests
{
    private const string ScoreStep = "/api/ValidationScoring/score-step";
    private const string ExtractClaims = "/api/ValidationScoring/extract-claims";

    private const string FollowUpResult =
        """{"score":0.4,"explanation":"Needs detail.","isFinal":false,"nextInquiry":"Where exactly?"}""";

    [Fact]
    public async Task ScoresAStepThroughTheAgentApi()
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => AgentResponse(FollowUpResult);
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0.4, body.RootElement.GetProperty("score").GetDouble());
        Assert.Equal("Needs detail.", body.RootElement.GetProperty("aiExplanation").GetString());
        Assert.False(body.RootElement.GetProperty("isFinal").GetBoolean());
        Assert.Equal("Where exactly?", body.RootElement.GetProperty("nextInquiry").GetString());

        var request = Assert.Single(app.Perplexity.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/v1/agent", request.Path);
        Assert.Equal("Bearer test-key", request.Authorization);
        using var agentRequest = JsonDocument.Parse(request.Body);
        Assert.Equal("perplexity/sonar", agentRequest.RootElement.GetProperty("model").GetString());
        Assert.False(agentRequest.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal(4_000, agentRequest.RootElement.GetProperty("max_output_tokens").GetInt32());
        Assert.Equal("json_schema", agentRequest.RootElement.GetProperty("response_format").GetProperty("type").GetString());
    }

    [Fact]
    public async Task AnswersTheHealthCheckWithoutTheServiceKey()
    {
        await using var app = new ValidationScoringApp();
        var client = app.CreateHttpsClient(apiKey: null);

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(app.Perplexity.Requests);
    }

    [Theory]
    [InlineData(ScoreStep, null)]
    [InlineData(ScoreStep, "wrong-key")]
    [InlineData(ExtractClaims, null)]
    [InlineData(ExtractClaims, "wrong-key")]
    public async Task RejectsCallersWithoutTheServiceKey(string path, string? apiKey)
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => AgentResponse(FollowUpResult);
        var client = app.CreateHttpsClient(apiKey);

        using var response = await client.PostAsJsonAsync(path, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(app.Perplexity.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DoesNotStartWithoutAServiceKey(string? configuredApiKey)
    {
        await using var app = new ValidationScoringApp { ConfiguredApiKey = configuredApiKey };

        // Without this check an empty key would match a caller that sends an empty header.
        Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient());
    }

    [Fact]
    public async Task ReturnsExtractedClaimsWithEnumNames()
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => AgentResponse(
            """{"claims":[{"category":"Location","subject":"Self","text":"The user lives in Berlin.","validFrom":"2019-01-01","validTo":null}]}""");
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(
            ExtractClaims,
            new { question = "Where do you live?", initialAnswer = "In Berlin since 2019.", inquiries = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var claim = Assert.Single(body.RootElement.GetProperty("claims").EnumerateArray());
        Assert.Equal("Location", claim.GetProperty("category").GetString());
        Assert.Equal("Self", claim.GetProperty("subject").GetString());
        Assert.Equal("2019-01-01", claim.GetProperty("validFrom").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task RetriesATransientProviderFailure(HttpStatusCode transientStatusCode)
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => app.Perplexity.Requests.Count == 1
            ? new HttpResponseMessage(transientStatusCode)
            : AgentResponse(FollowUpResult);
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, app.Perplexity.Requests.Count);
    }

    [Fact]
    public async Task GivesUpAfterTheConfiguredRetries()
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(1 + new PerplexitySettings().MaxRetryAttempts, app.Perplexity.Requests.Count);
    }

    [Fact]
    public async Task DoesNotRetryARejectedRequest()
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Single(app.Perplexity.Requests);
    }

    [Fact]
    public async Task ReportsAnIncompleteProviderResponseAsBadGateway()
    {
        await using var app = new ValidationScoringApp();
        app.Perplexity.Respond = _ => StubHttpMessageHandler.Json(
            """{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output":[{"type":"message","role":"assistant","content":[{"type":"output_text","text":"{\"score\":0.4,\"explan"}]}]}""");
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Single(app.Perplexity.Requests);
    }

    [Fact]
    public async Task ReportsAProviderTimeoutAsGatewayTimeout()
    {
        await using var app = new ValidationScoringApp { AttemptTimeout = TimeSpan.FromMilliseconds(100) };
        app.Perplexity.NeverResponds = true;
        var client = app.CreateHttpsClient();

        using var response = await client.PostAsJsonAsync(ScoreStep, ScoreStepRequest());

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal(1 + new PerplexitySettings().MaxRetryAttempts, app.Perplexity.Requests.Count);
    }

    [Fact]
    public async Task ReturnsValidationMessagesWithoutParameterNames()
    {
        await using var app = new ValidationScoringApp();
        var client = app.CreateHttpsClient();
        var longAnswer = new string('a', ValidationInputLimits.MaximumUserAnswerCharacters);

        // Each value is within its own limit, but together they exceed the limit for the prompt.
        using var response = await client.PostAsJsonAsync(ScoreStep, new
        {
            validationId = Guid.NewGuid(),
            question = "Where do you live?",
            initialAnswer = longAnswer,
            inquiries = Enumerable.Range(0, 5).Select(_ => new { inquiry = "Where exactly?", userAnswer = longAnswer })
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var message = await response.Content.ReadFromJsonAsync<string>();
        Assert.DoesNotContain("Parameter", message);
        Assert.Empty(app.Perplexity.Requests);
    }

    // The request in the shape that the generated client of BusinessService sends.
    private static object ScoreStepRequest() => new
    {
        validationId = Guid.NewGuid(),
        question = "Where do you live?",
        initialAnswer = "In Germany.",
        inquiries = new[] { new { inquiry = "Where exactly?", userAnswer = "In Berlin." } },
        newClaims = Array.Empty<object>(),
        candidates = Array.Empty<object>(),
        sourceAnswers = Array.Empty<object>()
    };

    // A completed response of the Agent API with the model output as text.
    private static HttpResponseMessage AgentResponse(string modelOutput) =>
        StubHttpMessageHandler.Json(JsonSerializer.Serialize(new
        {
            id = "resp_test",
            @object = "response",
            created_at = 1_800_000_000,
            model = "perplexity/sonar",
            status = "completed",
            output = new[]
            {
                new
                {
                    type = "message",
                    role = "assistant",
                    status = "completed",
                    content = new[] { new { type = "output_text", text = modelOutput } }
                }
            }
        }));
}
