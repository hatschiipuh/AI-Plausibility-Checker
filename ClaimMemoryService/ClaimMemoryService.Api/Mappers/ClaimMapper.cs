using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Domain;
using Riok.Mapperly.Abstractions;

namespace ClaimMemoryService.Api.Mappers;

// Unmapped members are build errors (RMG012, RMG020 in the project file).
// Every member that is not mapped must therefore be ignored explicitly here.
[Mapper]
public static partial class ClaimMapper
{
    // Set by the ClaimMemoryManager: identity, owner, timestamps, status, embedding and supersede data.
    [MapperIgnoreTarget(nameof(Claim.Id))]
    [MapperIgnoreTarget(nameof(Claim.UserId))]
    [MapperIgnoreTarget(nameof(Claim.CreatedAt))]
    [MapperIgnoreTarget(nameof(Claim.LastConfirmedAt))]
    [MapperIgnoreTarget(nameof(Claim.Status))]
    [MapperIgnoreTarget(nameof(Claim.Embedding))]
    [MapperIgnoreTarget(nameof(Claim.EmbeddingModel))]
    [MapperIgnoreTarget(nameof(Claim.SupersedesClaimId))]
    [MapperIgnoreTarget(nameof(Claim.PreviousValidTo))]
    [MapperIgnoreTarget(nameof(Claim.PreviousStatus))]
    public static partial Claim ToClaim(ClaimModel model);

    // Internal data that never leaves the service.
    [MapperIgnoreSource(nameof(Claim.UserId))]
    [MapperIgnoreSource(nameof(Claim.CreatedInValidationId))]
    [MapperIgnoreSource(nameof(Claim.CreatedAt))]
    [MapperIgnoreSource(nameof(Claim.Status))]
    [MapperIgnoreSource(nameof(Claim.Embedding))]
    [MapperIgnoreSource(nameof(Claim.EmbeddingModel))]
    [MapperIgnoreSource(nameof(Claim.SupersedesClaimId))]
    [MapperIgnoreSource(nameof(Claim.PreviousValidTo))]
    [MapperIgnoreSource(nameof(Claim.PreviousStatus))]
    public static partial ClaimCandidateModel ToCandidate(Claim claim, double similarity);
}
