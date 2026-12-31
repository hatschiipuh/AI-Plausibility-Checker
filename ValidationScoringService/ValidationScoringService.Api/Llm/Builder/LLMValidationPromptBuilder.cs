using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm.Builder;

public sealed class LLMValidationPromptBuilder
{
    public static LLMValidationPrompt Build(VSScoreStepRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var prompt = new LLMValidationPrompt()
        {
            OutputDefinition = new LLMValidationOutputDefinition
            {
                PairJudgments = request.NewClaims.Count == 0 ? null : []
            },
            Input = new LLMValidationPromptInput()
            {
                Question = request.Question,
                InitialAnswer = request.InitialAnswer,
                MaximumFollowUpQuestions = ValidationInputLimits.MaximumFollowUpQuestions,
                FollowUpQuestionsAsked = request.Inquiries.Count,
                RemainingFollowUpQuestions =
                    ValidationInputLimits.MaximumFollowUpQuestions - request.Inquiries.Count,
                Inquiries = request.Inquiries.Select(i => new LLMValidationPromptInquiry
                {
                    Inquiry = i.Inquiry,
                    UserAnswer = i.UserAnswer
                }).ToList(),
                ClaimContexts = request.NewClaims.Count == 0 ? null : request.NewClaims.Select((claim, index) =>
                    new LLMClaimContextPrompt
                    {
                        NewClaimIndex = index,
                        NewClaim = new LLMClaimPrompt
                        {
                            Category = claim.Category.ToString(),
                            Subject = claim.Subject.ToString(),
                            Text = claim.Text,
                            ValidFrom = claim.ValidFrom,
                            ValidTo = claim.ValidTo
                        },
                        Candidates = request.Candidates[index].Candidates.Select(candidate => new LLMCandidatePrompt
                        {
                            Id = candidate.Id,
                            Category = candidate.Category.ToString(),
                            Subject = candidate.Subject.ToString(),
                            Text = candidate.Text,
                            SourceAnswerId = candidate.SourceAnswerId,
                            ValidFrom = candidate.ValidFrom,
                            ValidTo = candidate.ValidTo,
                            LastConfirmedAt = candidate.LastConfirmedAt
                        }).ToList()
                    }).ToList(),
                SourceAnswers = request.NewClaims.Count == 0 ? null : request.SourceAnswers.Select(sourceAnswer =>
                    new LLMSourceAnswerPrompt
                    {
                        Id = sourceAnswer.Id,
                        Inquiry = sourceAnswer.Inquiry,
                        Answer = sourceAnswer.Answer
                    }).ToList()
            }

        };
        return prompt;
    }
}
