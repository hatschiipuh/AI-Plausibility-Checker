using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Model;
using ValidationScoringService.Api.Llm.Builder;

namespace ValidationScoringService.Api.Llm;

public sealed class LLMPerplexityClient : ILLMClient
{
    private readonly HttpClient httpClient;
    private readonly PerplexitySettings settings;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly ILogger<LLMPerplexityClient> logger;

    public LLMPerplexityClient(HttpClient httpClient, IOptions<PerplexitySettings> options, ILogger<LLMPerplexityClient> logger)
    {
        this.httpClient = httpClient;
        this.settings = options.Value;
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));

        httpClient.BaseAddress ??= new Uri(this.settings.BaseUrl);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", this.settings.ApiKey);
    }

    public async Task<LLMResultModel> EvaluateStepAsync(
    VSScoreStepRequest request,
    CancellationToken cancellationToken)
    {
        var prompt = LLMValidationPerplexitySonarPromptBuilder.Build(request);

        var clientRequest = LLMValidationPerplexityPromptToAgentRequestMapper.Map(
            this.settings.Model,
            prompt);

        var payload = await SendAsync(clientRequest, cancellationToken).ConfigureAwait(false);

        var followUpQuestionAllowed =
            request.Inquiries.Count < ValidationInputLimits.MaximumFollowUpQuestions;

        return ParseResultModel(payload, followUpQuestionAllowed);
    }

    public async Task<VSExtractClaimsResponse> ExtractClaimsAsync(
        VSExtractClaimsRequest request, CancellationToken cancellationToken)
    {
        var prompt = LLMExtractClaimsPromptBuilder.Build(request);
        var clientRequest = LLMExtractClaimsPromptToAgentRequestMapper.Map(settings.Model, prompt);
        var payload = await SendAsync(clientRequest, cancellationToken).ConfigureAwait(false);
        var result = Deserialize<LLMExtractClaimsResult>(GetResponseContent(payload));
        var validatedResult = LLMExtractClaimsResultValidator.Validate(result);
        if (result!.Claims!.Count > validatedResult.Claims!.Count)
        {
            logger.LogWarning(
                "Discarded {DiscardedCount} extracted claims that were invalid or exceeded the claim limit.",
                result.Claims.Count - validatedResult.Claims.Count);
        }

        return LLMExtractClaimsResponseMapper.Map(validatedResult);
    }

    private async Task<PerplexityAgentResponse> SendAsync(
        PerplexityAgentRequest request, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "v1/agent", request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PerplexityAgentResponse>(
            cancellationToken: cancellationToken).ConfigureAwait(false)
            ?? throw new LLMResponseException("Perplexity Agent API returned an empty response.");
    }

    private static LLMResultModel ParseResultModel(
        PerplexityAgentResponse response,
        bool followUpQuestionAllowed)
    {
        var normalizedContent = GetResponseContent(response);
        var result = Deserialize<LLMResultModel>(normalizedContent);

        if (result is null)
        {
            throw new LLMResponseException(
                "Perplexity Agent API response could not be parsed into LLMResultModel.");
        }

        return LLMResultModelValidator.Validate(result, followUpQuestionAllowed);
    }

    private static T? Deserialize<T>(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(content, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new LLMResponseException("Perplexity Agent API returned invalid JSON.", exception);
        }
    }

    private static string GetResponseContent(PerplexityAgentResponse response)
    {
        var responseText = string.Join(
        Environment.NewLine,
            response.Output?
                .Where(item =>
                    item.Type == "message" &&
                    item.Role == "assistant")
                .SelectMany(item => item.Content)
                .Where(item => item.Type == "output_text")
                .Select(item => item.Text?.Trim())
                .OfType<string>() ?? new List<string>());

        if (string.IsNullOrWhiteSpace(responseText))
            throw new LLMResponseException("Perplexity Agent API returned no content.");

        responseText = RemoveCodeFences(responseText);

        var normalizedContent = responseText.Trim();

        if (normalizedContent.StartsWith('"'))
        {
            normalizedContent = Deserialize<string>(normalizedContent)
                ?? throw new LLMResponseException("Content is an invalid JSON string.");
        }

        return normalizedContent;
    }

    private static string RemoveCodeFences(string content)
    {
        if (content.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = content.IndexOf('\n');
            if (firstNewLine >= 0)
                content = content[(firstNewLine + 1)..];

            var lastFence = content.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
                content = content[..lastFence];
        }

        return content.Trim();
    }
}
