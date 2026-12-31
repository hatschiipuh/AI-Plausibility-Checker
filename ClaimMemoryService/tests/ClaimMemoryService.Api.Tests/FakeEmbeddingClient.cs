using ClaimMemoryService.Api.Clients;

namespace ClaimMemoryService.Api.Tests;

public sealed class FakeEmbeddingClient : IEmbeddingClient
{
    public int Calls { get; private set; }
    public bool Fail { get; set; }

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        Calls++;
        if (Fail)
        {
            throw new HttpRequestException("Embedding failed.");
        }

        IReadOnlyList<float[]> vectors = texts.Select(text => text switch
        {
            "opposite" => new[] { -1f, 0f },
            "orthogonal" => new[] { 0f, 1f },
            _ => new[] { 1f, 0f }
        }).ToList();
        return Task.FromResult(vectors);
    }
}
