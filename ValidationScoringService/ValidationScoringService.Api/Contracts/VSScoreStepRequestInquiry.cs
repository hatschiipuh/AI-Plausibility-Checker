using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Contracts;

public class VSScoreStepRequestInquiry
{
    [Required]
    [StringLength(ValidationInputLimits.MaximumInquiryCharacters)]
    public string Inquiry { get; set; } = string.Empty;

    [Required]
    [StringLength(ValidationInputLimits.MaximumUserAnswerCharacters)]
    public string UserAnswer { get; set; } = string.Empty;
}
