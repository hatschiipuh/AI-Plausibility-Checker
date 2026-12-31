namespace ClaimMemoryService.Api.Contracts;

public sealed class SearchResponse
{
    public List<SearchResultModel> Results { get; set; } = [];
}
