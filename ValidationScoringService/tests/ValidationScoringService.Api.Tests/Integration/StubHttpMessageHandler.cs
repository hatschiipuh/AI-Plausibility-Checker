using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace ValidationScoringService.Api.Tests.Integration;

// Stands in for the Perplexity API. The client, the resilience pipeline, and the serialization
// stay real; only the network is replaced.
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> requests = new();

    public Func<RecordedRequest, HttpResponseMessage> Respond { get; set; } =
        _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

    // Simulates a provider that accepts the request but never answers.
    public bool NeverResponds { get; set; }

    public IReadOnlyCollection<RecordedRequest> Requests => requests;

    public static HttpResponseMessage Json(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var recorded = new RecordedRequest(
            request.Method, request.RequestUri!.AbsolutePath, body, request.Headers.Authorization?.ToString());
        requests.Enqueue(recorded);
        if (NeverResponds)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return Respond(recorded);
    }
}
