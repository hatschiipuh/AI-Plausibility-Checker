using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm.Builder;

public static class LLMExtractClaimsPromptBuilder
{
    public static LLMExtractClaimsPrompt Build(VSExtractClaimsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var currentDateUtc = DateOnly.FromDateTime(DateTime.UtcNow);
        if (request.Inquiries.Count == 0)
        {
            return new LLMExtractClaimsPrompt
            {
                Question = request.Question,
                Answer = request.InitialAnswer,
                CurrentDateUtc = currentDateUtc
            };
        }

        var latest = request.Inquiries[^1];
        return new LLMExtractClaimsPrompt
        {
            Question = request.Question,
            InitialAnswer = request.InitialAnswer,
            EarlierInquiries = request.Inquiries.Take(request.Inquiries.Count - 1)
                .Select(inquiry => new LLMValidationPromptInquiry
                {
                    Inquiry = inquiry.Inquiry,
                    UserAnswer = inquiry.UserAnswer
                }).ToList(),
            Inquiry = latest.Inquiry,
            Answer = latest.UserAnswer,
            CurrentDateUtc = currentDateUtc
        };
    }
}
