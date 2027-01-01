namespace ClaimMemoryService.Api.Clients;

public interface IEmbeddingClient
{
    Task<IReadOnlyList<sbyte[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
}
