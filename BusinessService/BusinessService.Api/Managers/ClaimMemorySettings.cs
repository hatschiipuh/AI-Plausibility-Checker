using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Managers;

public sealed class ClaimMemorySettings
{
    [Range(0.0, 1.0)]
    public double RefuteScoreThreshold { get; init; } = 0.3;

    // Limits one call to ClaimMemoryService, and all writes after a scored step together. It is
    // longer than the 30 seconds that ClaimMemoryService itself waits for the embeddings.
    [Range(1, 300)]
    public int TimeoutSeconds { get; init; } = 35;
}
