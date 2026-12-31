using System.ComponentModel.DataAnnotations;
using ClaimMemoryService.Api.Contracts;

namespace ClaimMemoryService.Api.Managers;

public sealed class SearchSettings
{
    [Range(1, ClaimLimits.MaximumCandidates)]
    public int TopK { get; init; } = ClaimLimits.MaximumCandidates;
}
