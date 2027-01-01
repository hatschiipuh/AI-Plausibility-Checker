using ClaimMemoryService.Api.Clients;

namespace ClaimMemoryService.Api.Tests;

public sealed class PerplexityEmbeddingMapperTests
{
    [Fact]
    public void DecodesSignedValuesAndRestoresInputOrder()
    {
        var response = new PerplexityEmbeddingResponse
        {
            Model = "test",
            Data =
            [
                new() { Index = 1, Embedding = Convert.ToBase64String([255, 1]) },
                new() { Index = 0, Embedding = Convert.ToBase64String([2, 0]) }
            ]
        };

        var vectors = PerplexityEmbeddingMapper.Map(response, "test", 2, 2);
        Assert.Equal(new sbyte[] { 2, 0 }, vectors[0]);
        Assert.Equal(new sbyte[] { -1, 1 }, vectors[1]);
    }

    [Fact]
    public void RejectsMalformedOrDuplicateEmbeddings()
    {
        var response = new PerplexityEmbeddingResponse
        {
            Model = "test",
            Data =
            [
                new() { Index = 0, Embedding = Convert.ToBase64String([1, 0]) },
                new() { Index = 0, Embedding = "not base64" }
            ]
        };

        Assert.Throws<HttpRequestException>(() => PerplexityEmbeddingMapper.Map(response, "test", 2, 2));
    }
}
