using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Security;

// Limits the requests of one user that create validations or score their steps within a time window.
public sealed class ValidationRateLimitSettings
{
    public const string PolicyName = "validation";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 60;

    [Range(1, 86_400)]
    public int WindowSeconds { get; init; } = 3_600;
}
