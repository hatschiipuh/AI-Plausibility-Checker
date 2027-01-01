using System.Net;
using System.Net.Http.Json;

namespace BusinessService.Api.Integration.Tests;

// Exercises registration and login through the real pipeline: model validation, the rate limiter,
// and the unique index of the database.
public sealed class AuthenticationTests
{
    private const string Register = "/api/Auth/register";
    private const string Login = "/api/Auth/login";

    [Theory]
    [InlineData("not-an-email", "Jane Doe", "supersecret123")]
    [InlineData("jane@example.com", "", "supersecret123")]
    [InlineData("jane@example.com", "Jane Doe", "short")]
    public async Task RejectsARegistrationWithMalformedInput(string email, string displayName, string password)
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();

        using var response = await client.PostAsJsonAsync(Register, new { email, displayName, password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(255, 10, 12)]
    [InlineData(20, 101, 12)]
    [InlineData(20, 10, 129)]
    public async Task RejectsARegistrationWithOverlongInput(int emailLength, int displayNameLength, int passwordLength)
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();
        const string domain = "@example.com";

        using var response = await client.PostAsJsonAsync(Register, new
        {
            email = new string('a', emailLength - domain.Length) + domain,
            displayName = new string('n', displayNameLength),
            password = new string('p', passwordLength)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RejectsALoginWithAnOverlongPassword()
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();

        using var response = await client.PostAsJsonAsync(
            Login, new { email = "jane@example.com", password = new string('p', 129) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ReportsSimultaneousRegistrationsWithTheSameEmailAsConflict()
    {
        await using var app = new BusinessServiceApp();
        var client = app.CreateAnonymousClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync(
            Register, new { email = "jane@example.com", displayName = "Jane Doe", password = "supersecret123" })));

        // Exactly one registration wins. The others are told that the email is taken, not that the server failed.
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Equal(7, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task LimitsLoginAndRegistrationAttemptsOfAClient()
    {
        await using var app = new BusinessServiceApp { AuthPermitLimit = 3 };
        var client = app.CreateAnonymousClient();
        var credentials = new { email = "jane@example.com", password = "wrong-password" };

        using var first = await client.PostAsJsonAsync(Login, credentials);
        using var second = await client.PostAsJsonAsync(Login, credentials);
        using var third = await client.PostAsJsonAsync(
            Register, new { email = "jane@example.com", displayName = "Jane Doe", password = "supersecret123" });
        using var rejectedLogin = await client.PostAsJsonAsync(Login, credentials);
        using var rejectedRegistration = await client.PostAsJsonAsync(
            Register, new { email = "john@example.com", displayName = "John Doe", password = "supersecret123" });

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedLogin.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedRegistration.StatusCode);
        Assert.InRange(rejectedLogin.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }

    [Fact]
    public async Task DoesNotLimitTheOtherEndpoints()
    {
        await using var app = new BusinessServiceApp { AuthPermitLimit = 1 };
        var client = await app.CreateClientForNewUserAsync();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await client.GetAsync("/api/Auth/me");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task CountsTheClientsBehindTheReverseProxySeparately()
    {
        await using var app = new BusinessServiceApp { AuthPermitLimit = 2, TrustForwardedHeaders = true };
        var client = app.CreateAnonymousClient();

        using var first = await LoginFromAsync(client, "203.0.113.10");
        using var second = await LoginFromAsync(client, "203.0.113.10");
        using var rejected = await LoginFromAsync(client, "203.0.113.10");
        using var otherClient = await LoginFromAsync(client, "203.0.113.20");

        // The proxy appends the address it saw. An address that the client put in front does not count.
        using var disguised = await LoginFromAsync(client, "198.51.100.99, 203.0.113.10");

        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, otherClient.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, disguised.StatusCode);
    }

    [Fact]
    public async Task IgnoresForwardedAddressesWithoutAReverseProxy()
    {
        await using var app = new BusinessServiceApp { AuthPermitLimit = 2 };
        var client = app.CreateAnonymousClient();

        using var first = await LoginFromAsync(client, "203.0.113.10");
        using var second = await LoginFromAsync(client, "203.0.113.20");
        using var rejected = await LoginFromAsync(client, "203.0.113.30");

        // Without a proxy the header comes from the client, so it must not buy a fresh budget.
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    private static async Task<HttpResponseMessage> LoginFromAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Login)
        {
            Content = JsonContent.Create(new { email = "jane@example.com", password = "wrong-password" })
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return await client.SendAsync(request);
    }
}
