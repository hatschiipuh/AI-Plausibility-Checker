using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Timeout;

namespace ClaimMemoryService.Api.Clients;

public sealed class EmbeddingPerplexityClient(
    HttpClient httpClient,
    IOptions<EmbeddingSettings> embeddingSettings) : IEmbeddingClient
{
    public async Task<IReadOnlyList<sbyte[]>> EmbedAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
        {
            return [];
        }

        var settings = embeddingSettings.Value;
        var request = new PerplexityEmbeddingRequest
        {
            Model = settings.Model,
            Input = texts,
            InputType = settings.InputType
        };

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "v1/embeddings", request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<PerplexityEmbeddingResponse>(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return PerplexityEmbeddingMapper.Map(
                result, settings.Model, settings.Dimensions[settings.Model], texts.Count);
        }
        catch (JsonException exception)
        {
            throw new HttpRequestException("The embeddings response is invalid.", exception);
        }
        catch (Exception exception) when (IsTimeout(exception, cancellationToken))
        {
            throw new TimeoutException("The embeddings request timed out.", exception);
        }
        catch (ExecutionRejectedException exception)
        {
            // The resilience pipeline rejected the call without sending it, for example while the circuit is open.
            throw new HttpRequestException("The embeddings request is temporarily not sent.", exception);
        }
    }

    // The resilience pipeline reports a timeout as TimeoutRejectedException, HttpClient as a cancellation
    // that the caller did not request.
    private static bool IsTimeout(Exception exception, CancellationToken cancellationToken) =>
        exception is TimeoutRejectedException
        || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested;
}
