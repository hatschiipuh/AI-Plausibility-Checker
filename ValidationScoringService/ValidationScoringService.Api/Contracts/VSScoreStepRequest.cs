using System;
using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Contracts;

public sealed class VSScoreStepRequest
{
    public Guid ValidationId { get; set; }

    [Required]
    [StringLength(ValidationInputLimits.MaximumQuestionCharacters)]
    public string Question { get; set; } = string.Empty;

    [Required]
    [StringLength(ValidationInputLimits.MaximumInitialAnswerCharacters)]
    public string InitialAnswer { get; set; } = string.Empty;

    [Required]
    [MaxLength(ValidationInputLimits.MaximumFollowUpQuestions)]
    public List<VSInquiryModel> Inquiries { get; set; } = new List<VSInquiryModel>();

    public List<VSExtractedClaimModel> NewClaims { get; set; } = [];

    public List<VSClaimCandidatesModel> Candidates { get; set; } = [];

    public List<VSSourceAnswerModel> SourceAnswers { get; set; } = [];
}
