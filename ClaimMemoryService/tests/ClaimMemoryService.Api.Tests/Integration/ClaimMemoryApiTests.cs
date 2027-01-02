using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ClaimMemoryService.Api.Tests.Integration;

// Exercises the service boundaries: the HTTP API that BusinessService calls on one side, and the
// requests to the Perplexity Embeddings API on the other.
public sealed class ClaimMemoryApiTests
{
    private const string Claims = "/api/ClaimMemory/Claims";
    private const string Reembed = "/api/ClaimMemory/Admin/Reembed";
    private const string ClaimText = "The user lives in Berlin.";

    [Fact]
    public async Task AnswersTheHealthCheckWithoutCredentials()
    {
        await using var app = new ClaimMemoryApp();
        var client = app.CreateAnonymousClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(app.Perplexity.Requests);
    }

    [Fact]
    public async Task RejectsRequestsWithoutValidCredentials()
    {
        await using var app = new ClaimMemoryApp();
        var anonymous = app.CreateAnonymousClient();
        var foreignToken = app.CreateClientForUser(Guid.NewGuid(), signingKey: "another-signing-key-0123456789abcdef-xyz");
        var user = app.CreateClientForUser(Guid.NewGuid());

        using var withoutToken = await anonymous.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });
        using var withForeignToken = await foreignToken.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });
        using var adminWithoutKey = await anonymous.PostAsync(Reembed, null);
        using var adminWithUserToken = await user.PostAsync(Reembed, null);

        Assert.Equal(HttpStatusCode.Unauthorized, withoutToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, withForeignToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminWithoutKey.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminWithUserToken.StatusCode);
        Assert.Empty(app.Perplexity.Requests);
    }

    [Fact]
    public async Task StoresAClaimAndFindsItForTheSameUserOnly()
    {
        await using var app = new ClaimMemoryApp();
        app.Perplexity.Respond = EmbeddingsResponse;
        var owner = app.CreateClientForUser(Guid.NewGuid());
        var otherUser = app.CreateClientForUser(Guid.NewGuid());
        var validationId = Guid.NewGuid();
        var stepId = Guid.NewGuid();

        // The request in the shape that the generated client of BusinessService sends.
        using var created = await owner.PostAsJsonAsync($"{Claims}/Create", new
        {
            claims = new[]
            {
                new
                {
                    category = "Location",
                    subject = "Self",
                    text = ClaimText,
                    validFrom = "2019-01-01",
                    validTo = (string?)null,
                    createdInValidationId = validationId,
                    createdInStepId = stepId
                }
            }
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var createdBody = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var claimId = Assert.Single(createdBody.RootElement.GetProperty("ids").EnumerateArray()).GetGuid();

        using var found = await owner.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        using var foundBody = JsonDocument.Parse(await found.Content.ReadAsStringAsync());
        var candidate = Assert.Single(
            Assert.Single(foundBody.RootElement.GetProperty("results").EnumerateArray()).GetProperty("candidates").EnumerateArray());
        Assert.Equal(claimId, candidate.GetProperty("id").GetGuid());
        Assert.Equal(ClaimText, candidate.GetProperty("text").GetString());
        Assert.Equal("Location", candidate.GetProperty("category").GetString());
        Assert.Equal("Self", candidate.GetProperty("subject").GetString());
        Assert.Equal("2019-01-01", candidate.GetProperty("validFrom").GetString());
        Assert.Equal(stepId, candidate.GetProperty("createdInStepId").GetGuid());
        Assert.Equal(1, candidate.GetProperty("similarity").GetDouble(), precision: 5);
        Assert.EndsWith("Z", candidate.GetProperty("lastConfirmedAt").GetString());

        using var hidden = await otherUser.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });
        using var hiddenBody = JsonDocument.Parse(await hidden.Content.ReadAsStringAsync());
        Assert.Empty(
            Assert.Single(hiddenBody.RootElement.GetProperty("results").EnumerateArray()).GetProperty("candidates").EnumerateArray());

        var embeddingsRequest = app.Perplexity.Requests.First();
        Assert.Equal(HttpMethod.Post, embeddingsRequest.Method);
        Assert.Equal("/v1/embeddings", embeddingsRequest.Path);
        Assert.Equal("Bearer test-key", embeddingsRequest.Authorization);
        using var embeddingsBody = JsonDocument.Parse(embeddingsRequest.Body);
        Assert.Equal(ClaimMemoryApp.EmbeddingModel, embeddingsBody.RootElement.GetProperty("model").GetString());
        Assert.Equal("base64_int8", embeddingsBody.RootElement.GetProperty("encoding_format").GetString());
        Assert.Equal(ClaimText, Assert.Single(embeddingsBody.RootElement.GetProperty("input").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task ReembedsClaimsForTheAdminKey()
    {
        await using var app = new ClaimMemoryApp();
        app.Perplexity.Respond = EmbeddingsResponse;
        var admin = app.CreateAnonymousClient();
        admin.DefaultRequestHeaders.Add("X-Api-Key", ClaimMemoryApp.AdminApiKey);

        using var response = await admin.PostAsync(Reembed, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(0, body.RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task RetriesATransientEmbeddingFailure()
    {
        await using var app = new ClaimMemoryApp();
        app.Perplexity.Respond = request => app.Perplexity.Requests.Count == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : EmbeddingsResponse(request);
        var client = app.CreateClientForUser(Guid.NewGuid());

        using var response = await client.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, app.Perplexity.Requests.Count);
    }

    [Fact]
    public async Task ReportsARejectedEmbeddingRequestAsBadGatewayWithoutRetry()
    {
        await using var app = new ClaimMemoryApp();
        app.Perplexity.Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var client = app.CreateClientForUser(Guid.NewGuid());

        using var response = await client.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Single(app.Perplexity.Requests);
    }

    [Fact]
    public async Task ReportsAnEmbeddingTimeoutAsGatewayTimeout()
    {
        await using var app = new ClaimMemoryApp { AttemptTimeout = TimeSpan.FromMilliseconds(100) };
        app.Perplexity.NeverResponds = true;
        var client = app.CreateClientForUser(Guid.NewGuid());

        using var response = await client.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { ClaimText } });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Fact]
    public async Task ReturnsValidationMessagesWithoutParameterNames()
    {
        await using var app = new ClaimMemoryApp();
        var client = app.CreateClientForUser(Guid.NewGuid());

        using var response = await client.PostAsJsonAsync($"{Claims}/Search", new { texts = new[] { " " } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("The claim texts are invalid.", await response.Content.ReadFromJsonAsync<string>());
        Assert.Empty(app.Perplexity.Requests);
    }

    // One identical vector per input text, in the base64 int8 format of the Embeddings API.
    private static HttpResponseMessage EmbeddingsResponse(RecordedRequest request)
    {
        using var body = JsonDocument.Parse(request.Body);
        var vector = Convert.ToBase64String(Enumerable.Repeat((byte)1, ClaimMemoryApp.EmbeddingDimensions).ToArray());

        return StubHttpMessageHandler.Json(JsonSerializer.Serialize(new
        {
            model = ClaimMemoryApp.EmbeddingModel,
            data = Enumerable.Range(0, body.RootElement.GetProperty("input").GetArrayLength())
                .Select(index => new { index, embedding = vector })
        }));
    }
}
