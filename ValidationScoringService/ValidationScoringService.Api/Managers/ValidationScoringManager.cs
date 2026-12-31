using System;
using System.Threading;
using System.Threading.Tasks;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Extensions;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Managers;

public sealed class ValidationScoringManager : IValidationScoringManager
{
    private static readonly int MaximumSourceInquiryCharacters = Math.Max(
        ValidationInputLimits.MaximumQuestionCharacters, ValidationInputLimits.MaximumInquiryCharacters);
    private static readonly int MaximumSourceAnswerCharacters = Math.Max(
        ValidationInputLimits.MaximumInitialAnswerCharacters, ValidationInputLimits.MaximumUserAnswerCharacters);

    private readonly ILLMClient llmClient;
    private readonly ILogger<ValidationScoringManager> logger;

    public ValidationScoringManager(ILLMClient llmClient, ILogger<ValidationScoringManager> logger)
    {
        this.llmClient = llmClient ?? throw new ArgumentNullException(nameof(llmClient));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<VSScoreStepResponse> ScoreStepAsync(VSScoreStepRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ArgumentException.ThrowIfEmpty(request.ValidationId);

        ValidateConversation(request.Question, request.InitialAnswer, request.Inquiries);

        ValidateClaims(request);
        var modelResult = await llmClient.EvaluateStepAsync(request, cancellationToken).ConfigureAwait(false);
        var followUpQuestionLimitReached =
            request.Inquiries.Count == ValidationInputLimits.MaximumFollowUpQuestions;
        var isFinal = modelResult.IsFinal || followUpQuestionLimitReached;

        return new VSScoreStepResponse
        {
            Score = modelResult.Score,
            AiExplanation = modelResult.Explanation,
            IsFinal = isFinal,
            NextInquiry = isFinal ? null : modelResult.NextInquiry,
            PairJudgments = MapJudgments(request, modelResult.PairJudgments)
        };
    }

    public async Task<VSExtractClaimsResponse> ExtractClaimsAsync(VSExtractClaimsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateConversation(request.Question, request.InitialAnswer, request.Inquiries);
        return await llmClient.ExtractClaimsAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateConversation(
        string question, string initialAnswer, List<VSInquiryModel> inquiries)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            throw new ArgumentException("Question must not be empty.", nameof(question));
        }

        if (string.IsNullOrWhiteSpace(initialAnswer))
        {
            throw new ArgumentException("InitialAnswer must not be empty.", nameof(initialAnswer));
        }

        if (question.Length > ValidationInputLimits.MaximumQuestionCharacters)
        {
            throw new ArgumentException(
                $"Question cannot exceed {ValidationInputLimits.MaximumQuestionCharacters} characters.",
                nameof(question));
        }

        if (initialAnswer.Length > ValidationInputLimits.MaximumInitialAnswerCharacters)
        {
            throw new ArgumentException(
                $"InitialAnswer cannot exceed {ValidationInputLimits.MaximumInitialAnswerCharacters} characters.",
                nameof(initialAnswer));
        }

        if (inquiries is null)
        {
            throw new ArgumentException("Inquiries must not be null.", nameof(inquiries));
        }

        if (inquiries.Count > ValidationInputLimits.MaximumFollowUpQuestions)
        {
            throw new ArgumentException(
                $"A validation cannot contain more than {ValidationInputLimits.MaximumFollowUpQuestions} follow-up questions.",
                nameof(inquiries));
        }

        long totalPromptInputCharacters = question.Length + initialAnswer.Length;

        foreach (var inquiry in inquiries)
        {
            if (inquiry is null)
            {
                throw new ArgumentException("Inquiries must not contain null items.", nameof(inquiries));
            }

            if (string.IsNullOrWhiteSpace(inquiry.Inquiry) || string.IsNullOrWhiteSpace(inquiry.UserAnswer))
            {
                throw new ArgumentException("Every follow-up inquiry and answer is required.", nameof(inquiries));
            }

            if (inquiry.Inquiry.Length > ValidationInputLimits.MaximumInquiryCharacters)
            {
                throw new ArgumentException(
                    $"Inquiry cannot exceed {ValidationInputLimits.MaximumInquiryCharacters} characters.",
                    nameof(inquiries));
            }

            if (inquiry.UserAnswer.Length > ValidationInputLimits.MaximumUserAnswerCharacters)
            {
                throw new ArgumentException(
                    $"UserAnswer cannot exceed {ValidationInputLimits.MaximumUserAnswerCharacters} characters.",
                    nameof(inquiries));
            }

            totalPromptInputCharacters += inquiry.Inquiry.Length + (long)inquiry.UserAnswer.Length;
        }

        if (totalPromptInputCharacters > ValidationInputLimits.MaximumPromptInputCharacters)
        {
            throw new ArgumentException(
                $"Prompt input cannot exceed {ValidationInputLimits.MaximumPromptInputCharacters} characters.",
                nameof(inquiries));
        }
    }

    private static void ValidateClaims(VSScoreStepRequest request)
    {
        if (request.NewClaims is null || request.Candidates is null || request.SourceAnswers is null
            || request.NewClaims.Count > ValidationInputLimits.MaximumClaims
            || request.Candidates.Count != request.NewClaims.Count)
        {
            throw new ArgumentException("The claim lists are invalid.", nameof(request));
        }

        var sourceAnswerIds = ValidateSourceAnswers(request.SourceAnswers);
        var referencedSourceAnswerIds = new HashSet<Guid>();
        long length = 0;
        for (var index = 0; index < request.NewClaims.Count; index++)
        {
            var claim = request.NewClaims[index];
            var candidates = request.Candidates[index]?.Candidates;
            if (claim is null || !IsValidClaim(claim.Category, claim.Subject, claim.Text, claim.ValidFrom, claim.ValidTo)
                || candidates is null || candidates.Count > ValidationInputLimits.MaximumCandidatesPerClaim)
            {
                throw new ArgumentException("The claim input is invalid.", nameof(request));
            }

            length += claim.Text.Length;
            var ids = new HashSet<Guid>();
            foreach (var candidate in candidates)
            {
                if (candidate is null || candidate.Id == Guid.Empty || !ids.Add(candidate.Id)
                    || !IsValidClaim(candidate.Category, candidate.Subject, candidate.Text, candidate.ValidFrom, candidate.ValidTo)
                    || !double.IsFinite(candidate.Similarity) || candidate.Similarity < -1 || candidate.Similarity > 1
                    || !sourceAnswerIds.Contains(candidate.SourceAnswerId))
                {
                    throw new ArgumentException("The claim candidate is invalid.", nameof(request));
                }

                referencedSourceAnswerIds.Add(candidate.SourceAnswerId);
                length += candidate.Text.Length;
            }
        }

        if (length > ValidationInputLimits.MaximumClaimPromptCharacters)
        {
            throw new ArgumentException("The claim prompt exceeds the allowed length.", nameof(request));
        }

        if (!sourceAnswerIds.SetEquals(referencedSourceAnswerIds))
        {
            throw new ArgumentException("Every source answer must be referenced by a candidate.", nameof(request));
        }
    }

    private static HashSet<Guid> ValidateSourceAnswers(List<VSSourceAnswerModel> sourceAnswers)
    {
        var ids = new HashSet<Guid>();
        long length = 0;
        foreach (var sourceAnswer in sourceAnswers)
        {
            if (sourceAnswer is null || sourceAnswer.Id == Guid.Empty || !ids.Add(sourceAnswer.Id)
                || string.IsNullOrWhiteSpace(sourceAnswer.Inquiry)
                || sourceAnswer.Inquiry.Length > MaximumSourceInquiryCharacters
                || string.IsNullOrWhiteSpace(sourceAnswer.Answer)
                || sourceAnswer.Answer.Length > MaximumSourceAnswerCharacters)
            {
                throw new ArgumentException("The source answer is invalid.", nameof(sourceAnswers));
            }

            length += sourceAnswer.Inquiry.Length + (long)sourceAnswer.Answer.Length;
        }

        if (length > ValidationInputLimits.MaximumSourceAnswerPromptCharacters)
        {
            throw new ArgumentException("The source answers exceed the allowed length.", nameof(sourceAnswers));
        }

        return ids;
    }

    private static bool IsValidClaim(
        VSClaimCategory category, VSClaimSubject subject, string? text,
        DateOnly? validFrom, DateOnly? validTo) =>
        Enum.IsDefined(category) && Enum.IsDefined(subject)
        && !string.IsNullOrWhiteSpace(text) && text.Length <= ValidationInputLimits.MaximumClaimTextCharacters
        && (validFrom is null || validTo is null || validTo >= validFrom);

    private List<VSClaimJudgmentModel> MapJudgments(VSScoreStepRequest request, List<LLMClaimJudgment>? judgments)
    {
        var result = new List<VSClaimJudgmentModel>();
        var expectedCount = request.Candidates.Sum(candidates => candidates.Candidates.Count);
        if (expectedCount == 0)
        {
            return result;
        }

        judgments ??= [];
        var missingCount = 0;
        var invalidCount = 0;
        for (var index = 0; index < request.Candidates.Count; index++)
        {
            foreach (var candidate in request.Candidates[index].Candidates)
            {
                var matching = judgments.Where(judgment => judgment is not null
                    && judgment.NewClaimIndex == index && judgment.CandidateId == candidate.Id).ToList();
                if (matching.Count == 0)
                {
                    missingCount++;
                    continue;
                }

                if (matching.Any(judgment => judgment.Verdict is null
                    || !Enum.GetNames<VSClaimVerdict>().Contains(judgment.Verdict, StringComparer.OrdinalIgnoreCase)))
                {
                    invalidCount++;
                    continue;
                }

                var verdicts = matching.Select(judgment =>
                    Enum.Parse<VSClaimVerdict>(judgment.Verdict!, true)).Distinct().ToList();
                if (verdicts.Count != 1)
                {
                    invalidCount++;
                    continue;
                }

                result.Add(new VSClaimJudgmentModel
                {
                    NewClaimIndex = index,
                    CandidateId = candidate.Id,
                    Verdict = verdicts[0]
                });
            }
        }

        var unknownCount = judgments.Count(judgment => judgment?.NewClaimIndex is not { } claimIndex
            || claimIndex < 0 || claimIndex >= request.Candidates.Count
            || !request.Candidates[claimIndex].Candidates.Any(candidate => candidate.Id == judgment.CandidateId));
        if (missingCount > 0 || invalidCount > 0 || unknownCount > 0)
        {
            logger.LogWarning(
                "Discarded pair judgments: {ExpectedCount} expected, {AcceptedCount} accepted, {MissingCount} missing, {InvalidCount} invalid or conflicting, {UnknownCount} unknown.",
                expectedCount, result.Count, missingCount, invalidCount, unknownCount);
        }

        return result;
    }
}
