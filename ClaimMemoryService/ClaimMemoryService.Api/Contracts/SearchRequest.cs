namespace ClaimMemoryService.Api.Contracts;

public sealed class SearchRequest
{
    public List<string> Texts { get; set; } = [];
}
