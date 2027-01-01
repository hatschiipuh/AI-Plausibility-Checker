using System.ComponentModel.DataAnnotations;

namespace BusinessService.Api.Contracts;

public sealed class ValidateStepRequest
{
    // The pending step to score. The inquiry is read from this step, never from the client.
    [Required]
    public Guid StepId { get; set; }

    // Required for a follow-up step. Must be omitted for the initial step, which already stores its answer.
    [StringLength(ValidationInputLimits.MaximumUserAnswerCharacters)]
    public string? UserAnswer { get; set; }
}
