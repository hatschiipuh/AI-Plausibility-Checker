using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace BusinessService.Api.Integration.Tests;

// Exercises the service boundaries: the public HTTP API on one side, and the requests that the
// generated clients send to ValidationScoringService and ClaimMemoryService on the other.
public sealed class ValidationFlowTests
{
    private const string Validations = "/api/BusinessService/Validations";

    // Responses in the shape that ValidationScoringService and ClaimMemoryService return.
    private const string ExtractedClaim =
        """{"claims":[{"category":"Location","subject":"Self","text":"The user lives in Berlin.","validFrom":null,"validTo":null}]}""";
    private const string NoClaims = """{"claims":[]}""";
    private const string FollowUpScore =
        """{"score":0.4,"aiExplanation":"Needs detail.","isFinal":false,"nextInquiry":"Where exactly?","pairJudgments":[]}""";
    private const string FinalScore =
        """{"score":0.9,"aiExplanation":"Plausible.","isFinal":true,"nextInquiry":null,"pairJudgments":[]}""";
    private const string NoCandidates = """{"results":[{"candidates":[]}]}""";

    [Fact]
    public async Task RejectsRequestsWithoutToken()
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();

        using var details = await client.GetAsync($"{Validations}/GetValidationDetails?validationId={Guid.NewGuid()}");
        using var create = await client.PostAsJsonAsync(
            $"{Validations}/CreateValidation", new { question = "Where do you live?", initialAnswer = "In Germany." });

        Assert.Equal(HttpStatusCode.Unauthorized, details.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
    }

    [Fact]
    public async Task AnswersTheHealthCheckWithoutTokenAndWithoutDownstreamServices()
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(app.ScoringService.Requests);
        Assert.Empty(app.ClaimMemoryService.Requests);
    }

    [Fact]
    public async Task LimitsTheCallsToTheClaimMemoryWithTheConfiguredTimeout()
    {
        await using var app = new BusinessServiceApp();

        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("ClaimMemoryService");

        Assert.Equal(TimeSpan.FromSeconds(35), client.Timeout);
    }

    [Fact]
    public async Task RunsAValidationFromTheQuestionToTheFinalScore()
    {
        await using var app = new BusinessServiceApp();
        app.ScoringService.Respond = request => request.Path.EndsWith("/extract-claims", StringComparison.Ordinal)
            ? StubHttpMessageHandler.Json(ExtractedClaim)
            : StubHttpMessageHandler.Json(
                app.ScoringService.RequestsTo("/score-step").Count() == 1 ? FollowUpScore : FinalScore);
        app.ClaimMemoryService.Respond = request => request.Path.EndsWith("/Claims/Search", StringComparison.Ordinal)
            ? StubHttpMessageHandler.Json(NoCandidates)
            : StubHttpMessageHandler.Json($$"""{"ids":["{{Guid.NewGuid()}}"]}""");
        var client = await app.CreateClientForNewUserAsync();

        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var initialStepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        using var firstScore = await ReadJsonAsync(
            await ValidateStepAsync(client, validationId, new { stepId = initialStepId }), HttpStatusCode.OK);
        var followUpStepId = firstScore.RootElement.GetProperty("nextStepId").GetGuid();
        Assert.False(firstScore.RootElement.GetProperty("isCompleted").GetBoolean());
        Assert.Equal("Where exactly?", firstScore.RootElement.GetProperty("nextInquiry").GetString());

        using var finalScore = await ReadJsonAsync(
            await ValidateStepAsync(client, validationId, new { stepId = followUpStepId, userAnswer = "In Berlin." }),
            HttpStatusCode.OK);
        Assert.True(finalScore.RootElement.GetProperty("isCompleted").GetBoolean());
        Assert.Equal(0.9, finalScore.RootElement.GetProperty("score").GetDouble());

        // The public API returns the steps in order and marks every timestamp as UTC.
        using var details = await ReadJsonAsync(
            await client.GetAsync($"{Validations}/GetValidationDetails?validationId={validationId}"), HttpStatusCode.OK);
        var steps = details.RootElement.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(["Where do you live?", "Where exactly?"], steps.Select(step => step.GetProperty("inquiry").GetString()));
        Assert.Equal("In Berlin.", steps[1].GetProperty("userAnswer").GetString());
        Assert.True(steps[1].GetProperty("isFinal").GetBoolean());
        Assert.EndsWith("Z", details.RootElement.GetProperty("createdAt").GetString());
        Assert.All(steps, step => Assert.EndsWith("Z", step.GetProperty("createdAt").GetString()));

        // The scoring service receives the conversation with the inquiry that the server stored.
        using var scoringRequest = JsonDocument.Parse(app.ScoringService.RequestsTo("/score-step").Last().Body);
        Assert.Equal("Where do you live?", scoringRequest.RootElement.GetProperty("question").GetString());
        Assert.Equal("In Germany.", scoringRequest.RootElement.GetProperty("initialAnswer").GetString());
        var inquiry = Assert.Single(scoringRequest.RootElement.GetProperty("inquiries").EnumerateArray());
        Assert.Equal("Where exactly?", inquiry.GetProperty("inquiry").GetString());
        Assert.Equal("In Berlin.", inquiry.GetProperty("userAnswer").GetString());
        Assert.Equal(
            "The user lives in Berlin.",
            Assert.Single(scoringRequest.RootElement.GetProperty("newClaims").EnumerateArray()).GetProperty("text").GetString());

        // The scoring service is called with the service key instead of the user's token.
        Assert.NotEmpty(app.ScoringService.Requests);
        Assert.All(app.ScoringService.Requests, request =>
        {
            Assert.Equal(BusinessServiceApp.ScoringServiceApiKey, request.ApiKey);
            Assert.Null(request.Authorization);
        });

        // The claim memory service is called on behalf of the user and stores the claim with its source step.
        Assert.All(app.ClaimMemoryService.Requests, request =>
        {
            Assert.Equal(client.DefaultRequestHeaders.Authorization!.ToString(), request.Authorization);
            Assert.Null(request.ApiKey);
        });
        using var createClaims = JsonDocument.Parse(app.ClaimMemoryService.RequestsTo("/Claims/Create").First().Body);
        var claim = Assert.Single(createClaims.RootElement.GetProperty("claims").EnumerateArray());
        Assert.Equal("Location", claim.GetProperty("category").GetString());
        Assert.Equal(validationId, claim.GetProperty("createdInValidationId").GetGuid());
        Assert.Equal(initialStepId, claim.GetProperty("createdInStepId").GetGuid());
    }

    [Fact]
    public async Task KeepsTheStepPendingWhenTheScoringServiceFails()
    {
        await using var app = new BusinessServiceApp();
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        // The stubs answer with 500 until a test configures them.
        using var failed = await ValidateStepAsync(client, validationId, new { stepId });
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);

        app.ScoringService.Respond = request => StubHttpMessageHandler.Json(
            request.Path.EndsWith("/extract-claims", StringComparison.Ordinal) ? NoClaims : FinalScore);
        using var retried = await ValidateStepAsync(client, validationId, new { stepId });
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    [Fact]
    public async Task DoesNotStartWithoutAKeyForTheScoringService()
    {
        await using var app = new BusinessServiceApp { ConfiguredScoringServiceApiKey = null };

        Assert.Throws<OptionsValidationException>(() => app.CreateAnonymousClient());
    }

    [Fact]
    public async Task ReportsARejectedServiceKeyAsBadGateway()
    {
        await using var app = new BusinessServiceApp();
        app.ScoringService.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        using var response = await ValidateStepAsync(client, validationId, new { stepId });

        // A wrong key is a configuration error between the services, not a missing login of the user.
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task ReportsATimeoutOfTheScoringServiceAsGatewayTimeout()
    {
        await using var app = new BusinessServiceApp { DownstreamTimeout = TimeSpan.FromMilliseconds(200) };
        app.ScoringService.NeverResponds = true;
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);

        using var response = await ValidateStepAsync(
            client,
            validation.RootElement.GetProperty("id").GetGuid(),
            new { stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid() });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task PassesOnATimeoutThatTheScoringServiceReports()
    {
        await using var app = new BusinessServiceApp();
        app.ScoringService.Respond = request => request.Path.EndsWith("/extract-claims", StringComparison.Ordinal)
            ? StubHttpMessageHandler.Json(NoClaims)
            : StubHttpMessageHandler.Json("\"Perplexity Agent API did not respond in time.\"", HttpStatusCode.GatewayTimeout);
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);

        using var response = await ValidateStepAsync(
            client,
            validation.RootElement.GetProperty("id").GetGuid(),
            new { stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid() });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task RejectsASecondScoringOfTheSameStep()
    {
        await using var app = new BusinessServiceApp();
        app.ScoringService.Respond = request => StubHttpMessageHandler.Json(
            request.Path.EndsWith("/extract-claims", StringComparison.Ordinal) ? NoClaims : FollowUpScore);
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        using var first = await ValidateStepAsync(client, validationId, new { stepId });
        using var second = await ValidateStepAsync(client, validationId, new { stepId });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("Validation step is already scored.", await second.Content.ReadFromJsonAsync<string>());
        Assert.Single(app.ScoringService.RequestsTo("/score-step"));
    }

    [Fact]
    public async Task ReturnsValidationMessagesWithoutParameterNames()
    {
        await using var app = new BusinessServiceApp();
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        using var answerForInitialStep = await ValidateStepAsync(client, validationId, new { stepId, userAnswer = "Another answer" });
        using var emptyStepId = await ValidateStepAsync(client, validationId, new { stepId = Guid.Empty });

        Assert.Equal(HttpStatusCode.BadRequest, answerForInitialStep.StatusCode);
        Assert.Equal(
            "The validation step already contains its answer.",
            await answerForInitialStep.Content.ReadFromJsonAsync<string>());
        Assert.Equal(HttpStatusCode.BadRequest, emptyStepId.StatusCode);
        Assert.DoesNotContain("Parameter", await emptyStepId.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task HidesTheValidationsOfOtherUsers()
    {
        await using var app = new BusinessServiceApp();
        var owner = await app.CreateClientForNewUserAsync();
        var otherUser = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(owner);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var stepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();

        using var details = await otherUser.GetAsync($"{Validations}/GetValidationDetails?validationId={validationId}");
        using var score = await ValidateStepAsync(otherUser, validationId, new { stepId });

        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, score.StatusCode);
        Assert.Empty(app.ScoringService.Requests);
    }

    [Fact]
    public async Task LimitsTheValidationRequestsOfAUser()
    {
        await using var app = new BusinessServiceApp { ValidationPermitLimit = 2 };
        app.ScoringService.Respond = request => StubHttpMessageHandler.Json(
            request.Path.EndsWith("/extract-claims", StringComparison.Ordinal) ? NoClaims : FollowUpScore);
        var client = await app.CreateClientForNewUserAsync();
        using var validation = await CreateValidationAsync(client);
        var validationId = validation.RootElement.GetProperty("id").GetGuid();
        var initialStepId = validation.RootElement.GetProperty("pendingStepId").GetGuid();
        using var score = await ReadJsonAsync(
            await ValidateStepAsync(client, validationId, new { stepId = initialStepId }), HttpStatusCode.OK);
        var followUpStepId = score.RootElement.GetProperty("nextStepId").GetGuid();
        var scoringRequests = app.ScoringService.Requests.Count();

        using var rejectedStep = await ValidateStepAsync(
            client, validationId, new { stepId = followUpStepId, userAnswer = "In Berlin." });
        using var rejectedCreation = await client.PostAsJsonAsync(
            $"{Validations}/CreateValidation", new { question = "Where do you live?", initialAnswer = "In Germany." });
        using var details = await client.GetAsync($"{Validations}/GetValidationDetails?validationId={validationId}");

        // Creating and scoring share the budget. A rejected request never reaches the LLM, and reading stays possible.
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedStep.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedCreation.StatusCode);
        Assert.InRange(rejectedStep.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 3_600);
        Assert.Equal(scoringRequests, app.ScoringService.Requests.Count());
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
    }

    [Fact]
    public async Task CountsTheValidationRequestsOfEachUserSeparately()
    {
        await using var app = new BusinessServiceApp { ValidationPermitLimit = 1 };
        var firstUser = await app.CreateClientForNewUserAsync();
        var secondUser = await app.CreateClientForNewUserAsync();
        var request = new { question = "Where do you live?", initialAnswer = "In Germany." };

        // Both users share one client address, so only the user of the token can tell them apart.
        using var first = await firstUser.PostAsJsonAsync($"{Validations}/CreateValidation", request);
        using var rejected = await firstUser.PostAsJsonAsync($"{Validations}/CreateValidation", request);
        using var second = await secondUser.PostAsJsonAsync($"{Validations}/CreateValidation", request);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    private static async Task<JsonDocument> CreateValidationAsync(HttpClient client) =>
        await ReadJsonAsync(
            await client.PostAsJsonAsync(
                $"{Validations}/CreateValidation",
                new { question = "Where do you live?", initialAnswer = "In Germany." }),
            HttpStatusCode.OK);

    private static Task<HttpResponseMessage> ValidateStepAsync(HttpClient client, Guid validationId, object request) =>
        client.PostAsJsonAsync($"{Validations}/ValidateStep?validationId={validationId}", request);

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode expectedStatusCode)
    {
        using (response)
        {
            Assert.Equal(expectedStatusCode, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }
    }
}
