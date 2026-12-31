using System;
using System.ComponentModel.DataAnnotations;

namespace ValidationScoringService.Api.Contracts;

public class VSScoreStepRequest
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
    public List<VSScoreStepRequestInquiry> Inquiries { get; set; } = new List<VSScoreStepRequestInquiry>();

    public List<VSExtractedClaim> NewClaims { get; set; } = [];

    public List<VSClaimCandidates> Candidates { get; set; } = [];

    public List<VSSourceAnswer> SourceAnswers { get; set; } = [];
}
