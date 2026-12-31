using Memory = BusinessService.Api.Clients.ClaimMemoryService;
using Scoring = BusinessService.Api.Clients.ValidationScoringService;

namespace BusinessService.Api.Clients;

public static class ClaimMemoryMapper
{
    public static Memory.ClaimModel ToMemoryClaim(
        Scoring.VSExtractedClaimModel claim, Guid validationId, Guid stepId) => new()
        {
            Category = MapEnum<Memory.ClaimCategory>(claim.Category),
            Subject = MapEnum<Memory.ClaimSubject>(claim.Subject),
            Text = claim.Text,
            ValidFrom = claim.ValidFrom,
            ValidTo = claim.ValidTo,
            CreatedInValidationId = validationId,
            CreatedInStepId = stepId
        };

    public static Scoring.VSClaimCandidateModel ToScoringCandidate(Memory.ClaimCandidateModel candidate) => new()
    {
        Id = candidate.Id,
        Category = MapEnum<Scoring.VSClaimCategory>(candidate.Category),
        Subject = MapEnum<Scoring.VSClaimSubject>(candidate.Subject),
        Text = candidate.Text,
        SourceAnswerId = candidate.CreatedInStepId,
        ValidFrom = candidate.ValidFrom,
        ValidTo = candidate.ValidTo,
        LastConfirmedAt = candidate.LastConfirmedAt,
        Similarity = candidate.Similarity
    };

    private static T MapEnum<T>(Enum value) where T : struct, Enum =>
        Enum.IsDefined(value.GetType(), value)
        && Enum.TryParse<T>(value.ToString(), false, out var mapped)
        && Enum.IsDefined(mapped)
            ? mapped
            : throw new InvalidDataException("A claim contains an unsupported value.");
}
