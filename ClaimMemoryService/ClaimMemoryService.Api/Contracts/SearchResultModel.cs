namespace ClaimMemoryService.Api.Contracts;

public sealed class SearchResultModel
{
    public List<ClaimCandidateModel> Candidates { get; set; } = [];
}
