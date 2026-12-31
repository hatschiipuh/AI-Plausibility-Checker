namespace ClaimMemoryService.Api.Clients;

public static class PerplexityEmbeddingMapper
{
    public static IReadOnlyList<float[]> Map(
        PerplexityEmbeddingResponse? response,
        string model,
        int dimensions,
        int expectedCount)
    {
        if (response?.Model != model || response.Data is null || response.Data.Count != expectedCount)
        {
            throw new HttpRequestException("The embeddings response is invalid.");
        }

        var vectors = new float[expectedCount][];
        foreach (var item in response.Data)
        {
            if (item?.Index is not int index || index < 0 || index >= expectedCount
                || vectors[index] is not null || string.IsNullOrEmpty(item.Embedding))
            {
                throw new HttpRequestException("The embeddings response is invalid.");
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(item.Embedding);
            }
            catch (FormatException exception)
            {
                throw new HttpRequestException("The embeddings response is invalid.", exception);
            }

            if (bytes.Length != dimensions)
            {
                throw new HttpRequestException("The embeddings response has an invalid dimension.");
            }

            var vector = Array.ConvertAll(bytes, value => (float)unchecked((sbyte)value));
            if (vector.All(value => value == 0))
            {
                throw new HttpRequestException("The embeddings response contains a zero vector.");
            }

            vectors[index] = vector;
        }

        return vectors;
    }
}
