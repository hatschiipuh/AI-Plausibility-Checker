using ClaimMemoryService.Api.Clients;

namespace ClaimMemoryService.Api.Tests;

public sealed class FakeEmbeddingClient : IEmbeddingClient
{
    public int Calls { get; private set; }
    public bool Fail { get; set; }

    public Task<IReadOnlyList<sbyte[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        Calls++;
        if (Fail)
        {
            throw new HttpRequestException("Embedding failed.");
        }

        IReadOnlyList<sbyte[]> vectors = texts.Select(text => text switch
        {
            "opposite" => new sbyte[] { -1, 0 },
            "orthogonal" => new sbyte[] { 0, 1 },
            _ => new sbyte[] { 1, 0 }
        }).ToList();
        return Task.FromResult(vectors);
    }
}
