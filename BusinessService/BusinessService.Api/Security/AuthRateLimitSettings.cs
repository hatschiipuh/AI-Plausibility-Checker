using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Security;

// Limits the login and registration attempts of one client address within a time window.
public sealed class AuthRateLimitSettings
{
    public const string PolicyName = "auth";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 10;

    [Range(1, 3_600)]
    public int WindowSeconds { get; init; } = 60;
}
