using Memory = BusinessService.Api.Clients.ClaimMemoryService;
using Scoring = BusinessService.Api.Clients.ValidationScoringService;

namespace BusinessService.Api.Managers;

public sealed class ClaimMemoryContext
{
    public List<Scoring.VSExtractedClaim> Claims { get; } = [];
    public List<List<Memory.ClaimCandidateModel>> Candidates { get; } = [];
    public List<Scoring.VSClaimCandidates> ScoringCandidates { get; } = [];
    public List<Scoring.VSSourceAnswer> SourceAnswers { get; } = [];
    public HashSet<int> IncompleteCandidates { get; } = [];
}
