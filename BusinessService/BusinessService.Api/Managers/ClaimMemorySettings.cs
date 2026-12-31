using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Managers;

public sealed class ClaimMemorySettings
{
    [Range(0.0, 1.0)]
    public double RefuteScoreThreshold { get; init; } = 0.3;
}
