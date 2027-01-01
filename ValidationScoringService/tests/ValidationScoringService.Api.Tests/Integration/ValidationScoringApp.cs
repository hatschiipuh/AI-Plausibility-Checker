using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;
using ValidationScoringService.Api.Security;

namespace ValidationScoringService.Api.Tests.Integration;

// Hosts the real ValidationScoringService in memory, including the resilience pipeline of the
// LLM client. Only the Perplexity API is replaced by a stub.
public sealed class ValidationScoringApp : WebApplicationFactory<Program>
{
    public const string ApiKey = "integration-test-service-key";

    public StubHttpMessageHandler Perplexity { get; } = new();

    // The service key in the configuration of the service. Null leaves the key unconfigured.
    public string? ConfiguredApiKey { get; init; } = ApiKey;

    // Time limit for one call to the provider. Without a value the production limits apply, which
    // would make a timeout test take more than a minute.
    public TimeSpan? AttemptTimeout { get; init; }

    // Returns a client that sends the given service key, or no key for null.
    public HttpClient CreateHttpsClient(string? apiKey = ApiKey)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Add(ServiceApiKeyAuthenticationHandler.HeaderName, apiKey);
        }

        return client;
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Program validates these values on start, so they must already be part of the host configuration.
        var settings = new Dictionary<string, string?> { ["Perplexity:ApiKey"] = "test-key" };
        if (ConfiguredApiKey is not null)
        {
            settings["ServiceAuth:ApiKey"] = ConfiguredApiKey;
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
}
