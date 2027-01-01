using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Contracts;

public sealed class RegisterRequest
{
    [Required]
    [EmailAddress]
    [StringLength(AuthInputLimits.MaximumEmailCharacters)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [StringLength(AuthInputLimits.MaximumDisplayNameCharacters)]
    public string DisplayName { get; set; } = string.Empty;

    [Required]
    [StringLength(AuthInputLimits.MaximumPasswordCharacters, MinimumLength = AuthInputLimits.MinimumPasswordCharacters)]
    public string Password { get; set; } = string.Empty;
}
