using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.IdentityModel.Tokens;

namespace ClaimMemoryService.Api.Tests.Integration;

// Hosts the real ClaimMemoryService in memory: routing, both authentication schemes, JSON
// serialization, a SQLite database created by the migrations, and the resilience pipeline of
// the embeddings client. Only the Perplexity API is replaced by a stub.
public sealed class ClaimMemoryApp : WebApplicationFactory<Program>
{
    public const string AdminApiKey = "integration-test-admin-key";
    public const string EmbeddingModel = "test-embedding-model";
    public const int EmbeddingDimensions = 4;

    private const string SigningKey = "integration-test-signing-key-0123456789abcdef";
    private const string Issuer = "BusinessService";
    private const string Audience = "ClientApp";

    private readonly string databasePath =
        Path.Combine(Path.GetTempPath(), $"claim-memory-service-tests-{Guid.NewGuid():N}.db");

    public StubHttpMessageHandler Perplexity { get; } = new();

    // Time limit for one call to the provider. Without a value the production limits apply.
    public TimeSpan? AttemptTimeout { get; init; }

    public HttpClient CreateAnonymousClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    // Returns a client with a token in the format that BusinessService issues.
    public HttpClient CreateClientForUser(Guid userId, string signingKey = SigningKey)
    {
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims:
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString())
            ],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256));
        var client = CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", new JwtSecurityTokenHandler().WriteToken(token));

        return client;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program reads and validates these values on start, so they must already be part of the
        // host configuration.
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:ClaimMemory"] = $"Data Source={databasePath}",
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                ["Jwt:SigningKey"] = SigningKey,
                ["Admin:ApiKey"] = AdminApiKey,
                ["Perplexity:ApiKey"] = "test-key",
                ["Embedding:Model"] = EmbeddingModel,
                [$"Embedding:Dimensions:{EmbeddingModel}"] = EmbeddingDimensions.ToString()
            }));

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Keeps developer-specific settings such as user secrets out of the tests.
        builder.UseEnvironment("IntegrationTest");
        builder.ConfigureTestServices(services =>
        {
            services.ConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handlerBuilder => handlerBuilder.PrimaryHandler = Perplexity));

            // Same pipeline as in production, with shorter waits.
            services.PostConfigureAll<HttpStandardResilienceOptions>(options =>
            {
                options.Retry.Delay = TimeSpan.FromMilliseconds(1);
                if (AttemptTimeout is { } attemptTimeout)
                {
                    options.AttemptTimeout.Timeout = attemptTimeout;
                    options.TotalRequestTimeout.Timeout = attemptTimeout * 10;
                }
            });
        });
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
