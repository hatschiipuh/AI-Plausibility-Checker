namespace ValidationScoringService.Api.Contracts;

public static class ValidationInputLimits
{
    public const int MaximumQuestionCharacters = 2_000;
    public const int MaximumInitialAnswerCharacters = 8_000;
    public const int MaximumInquiryCharacters = 2_000;
    public const int MaximumExplanationCharacters = 4_000;
    public const int MaximumUserAnswerCharacters = 8_000;
    public const int MaximumFollowUpQuestions = 10;
    public const int MaximumPromptInputCharacters = 40_000;
    public const int MaximumClaims = 5;
    public const int MaximumClaimTextCharacters = 500;
    public const int MaximumCandidatesPerClaim = 5;
    public const int MaximumClaimPromptCharacters = 5_000;
    public const int MaximumSourceAnswerPromptCharacters = 20_000;
}
