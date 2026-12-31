using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Contracts;

public sealed class VSExtractClaimsRequest
{
    [Required]
    [StringLength(ValidationInputLimits.MaximumQuestionCharacters)]
    public string Question { get; set; } = string.Empty;

    [Required]
    [StringLength(ValidationInputLimits.MaximumInitialAnswerCharacters)]
    public string InitialAnswer { get; set; } = string.Empty;

    [Required]
    [MaxLength(ValidationInputLimits.MaximumFollowUpQuestions)]
    public List<VSScoreStepRequestInquiry> Inquiries { get; set; } = [];
}
