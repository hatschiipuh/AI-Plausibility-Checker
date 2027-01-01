using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace BusinessService.Api.Integration.Tests;

// Stands in for a downstream service behind a generated client. The client, its serialization,
// and its error handling stay real; only the network is replaced.
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<RecordedRequest> requests = new();

    public Func<RecordedRequest, HttpResponseMessage> Respond { get; set; } =
        _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);

    // Simulates a service that accepts the request but never answers.
    public bool NeverResponds { get; set; }

    public IReadOnlyCollection<RecordedRequest> Requests => requests;

    public IEnumerable<RecordedRequest> RequestsTo(string pathSuffix) =>
        requests.Where(request => request.Path.EndsWith(pathSuffix, StringComparison.Ordinal));

    public static HttpResponseMessage Json(string json, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);
        var recorded = new RecordedRequest(
            request.Method,
            request.RequestUri!.AbsolutePath,
            body,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("X-Api-Key", out var apiKeys) ? string.Join(",", apiKeys) : null);
        requests.Enqueue(recorded);
        if (NeverResponds)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return Respond(recorded);
    }
}
