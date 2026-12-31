using Memory = BusinessService.Api.Clients.ClaimMemoryService;
using Scoring = BusinessService.Api.Clients.ValidationScoringService;

namespace BusinessService.Api.Managers;

public sealed class ClaimMemoryContext
{
    public List<Scoring.VSExtractedClaimModel> Claims { get; } = [];
    public List<List<Memory.ClaimCandidateModel>> Candidates { get; } = [];
    public List<Scoring.VSClaimCandidatesModel> ScoringCandidates { get; } = [];
    public List<Scoring.VSSourceAnswerModel> SourceAnswers { get; } = [];
    public HashSet<int> IncompleteCandidates { get; } = [];
}
