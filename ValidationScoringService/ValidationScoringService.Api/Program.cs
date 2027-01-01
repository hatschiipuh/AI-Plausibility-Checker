using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Managers;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<IValidationScoringManager, ValidationScoringManager>();

builder.Services
    .AddOptions<PerplexitySettings>()
    .Bind(builder.Configuration.GetSection("Perplexity"))
    .ValidateDataAnnotations()
    .Validate(
        settings => PerplexitySettings.IsSupportedModel(settings.Model),
        $"Perplexity:Model must be one of: {string.Join(", ", PerplexitySettings.SupportedModels)}.")
    .Validate(
        settings => settings.TotalTimeoutSeconds > settings.AttemptTimeoutSeconds,
        "Perplexity:TotalTimeoutSeconds must be greater than Perplexity:AttemptTimeoutSeconds.")
    .ValidateOnStart();

// The pipeline limits each attempt and the whole call, and it retries transient failures with
// exponential backoff: timeouts, network errors, and the status 408, 429, and 5xx.
builder.Services
    .AddHttpClient<ILLMClient, LLMPerplexityClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
    .AddStandardResilienceHandler()
    .Configure((options, services) =>
    {
        var settings = services.GetRequiredService<IOptions<PerplexitySettings>>().Value;
        var attemptTimeout = TimeSpan.FromSeconds(settings.AttemptTimeoutSeconds);

        options.AttemptTimeout.Timeout = attemptTimeout;
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(settings.TotalTimeoutSeconds);
        options.Retry.MaxRetryAttempts = settings.MaxRetryAttempts;

        // The pipeline requires a sampling duration of at least twice the attempt timeout.
        if (options.CircuitBreaker.SamplingDuration < attemptTimeout * 2)
        {
            options.CircuitBreaker.SamplingDuration = attemptTimeout * 2;
        }
    });

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.MapControllers();

app.Run();
