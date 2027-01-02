using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BusinessService.Api.Integration.Tests;

// Hosts the real BusinessService in memory: routing, model binding, JWT authentication, JSON
// serialization, and a SQLite database created by the migrations. Only the two downstream
// services are replaced by stubs.
public sealed class BusinessServiceApp : WebApplicationFactory<Program>
{
    public const string ScoringServiceApiKey = "integration-test-scoring-key";

    private readonly string databasePath =
        Path.Combine(Path.GetTempPath(), $"business-service-tests-{Guid.NewGuid():N}.db");

    public StubHttpMessageHandler ScoringService { get; } = new();

    public StubHttpMessageHandler ClaimMemoryService { get; } = new();

    // The key for the scoring service in the configuration. Null leaves the key unconfigured.
    public string? ConfiguredScoringServiceApiKey { get; init; } = ScoringServiceApiKey;

    // Login and registration attempts per client and minute. The default keeps the limit out of
    // the way of tests that are not about it.
    public int AuthPermitLimit { get; init; } = 1_000;

    // Requests per user and hour that create a validation or score a step. The default keeps the
    // limit out of the way of tests that are not about it.
    public int ValidationPermitLimit { get; init; } = 1_000;

    // Whether the service takes the client address from X-Forwarded-For, as behind the reverse proxy.
    public bool TrustForwardedHeaders { get; init; }

    // Timeout of the calls to the downstream services. Set it before the first request.
    public TimeSpan? DownstreamTimeout { get; init; }

    public HttpClient CreateAnonymousClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    // Registers a new user and returns a client that sends the user's token.
    public async Task<HttpClient> CreateClientForNewUserAsync()
    {
        var client = CreateAnonymousClient();
        using var response = await client.PostAsJsonAsync("/api/Auth/register", new
        {
            email = $"{Guid.NewGuid():N}@example.com",
            displayName = "Test User",
            password = "Test-Passw0rd!"
        });
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", body.RootElement.GetProperty("accessToken").GetString());

        return client;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads these values while it registers the services, so they must already be
        // part of the host configuration.
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Business"] = $"Data Source={databasePath}",
            ["Jwt:SigningKey"] = "integration-test-signing-key-0123456789abcdef",
            ["ValidationScoringService:BaseUrl"] = "http://validation-scoring.test",
            ["ClaimMemoryService:BaseUrl"] = "http://claim-memory.test",
            ["AuthRateLimit:PermitLimit"] = AuthPermitLimit.ToString(CultureInfo.InvariantCulture),
            ["ValidationRateLimit:PermitLimit"] = ValidationPermitLimit.ToString(CultureInfo.InvariantCulture),
            ["ReverseProxy:TrustForwardedHeaders"] = TrustForwardedHeaders.ToString()
        };
        if (ConfiguredScoringServiceApiKey is not null)
        {
            settings["ValidationScoringService:ApiKey"] = ConfiguredScoringServiceApiKey;
        }

        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(settings));

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Keeps developer-specific settings such as user secrets out of the tests.
        builder.UseEnvironment("IntegrationTest");
        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient("ValidationScoringService", ApplyDownstreamTimeout)
                .ConfigurePrimaryHttpMessageHandler(() => ScoringService);
            services.AddHttpClient("ClaimMemoryService", ApplyDownstreamTimeout)
                .ConfigurePrimaryHttpMessageHandler(() => ClaimMemoryService);
        });
    }

    private void ApplyDownstreamTimeout(HttpClient client)
    {
        if (DownstreamTimeout is { } timeout)
        {
            client.Timeout = timeout;
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            SqliteConnection.ClearAllPools();
            File.Delete(databasePath);
        }
    }
}
