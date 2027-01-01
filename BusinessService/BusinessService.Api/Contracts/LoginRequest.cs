using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Contracts;

public sealed class LoginRequest
{
    [Required]
    [StringLength(AuthInputLimits.MaximumEmailCharacters)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [StringLength(AuthInputLimits.MaximumPasswordCharacters)]
    public string Password { get; set; } = string.Empty;
}
