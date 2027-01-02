using BusinessService.Api.Clients;
using BusinessService.Api.Contracts;
using BusinessService.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Memory = BusinessService.Api.Clients.ClaimMemoryService;
using Scoring = BusinessService.Api.Clients.ValidationScoringService;

namespace BusinessService.Api.Managers;

public sealed class ClaimMemoryManager(
    BusinessDbContext dbContext,
    Scoring.IValidationScoringServiceClient scoringClient,
    Memory.IClaimMemoryServiceClient memoryClient,
    IOptions<ClaimMemorySettings> settings,
    ILogger<ClaimMemoryManager> logger)
{
    public async Task<ClaimMemoryContext> PrepareAsync(
        Guid userId, string question, string initialAnswer, List<Scoring.VSInquiryModel> inquiries,
        CancellationToken cancellationToken)
    {
        var context = new ClaimMemoryContext();
        try
        {
            var extracted = await scoringClient.ExtractClaimsAsync(new Scoring.VSExtractClaimsRequest
            {
                Question = question,
                InitialAnswer = initialAnswer,
                Inquiries = inquiries
            }, cancellationToken).ConfigureAwait(false);
            if (extracted?.Claims is null)
            {
                throw new InvalidDataException("The claim extraction response is invalid.");
            }

            context.Claims.AddRange(extracted.Claims.Where(IsValidClaim)
                .Take(ValidationInputLimits.MaximumClaims));
        }
        catch (Exception exception) when (IsOptionalFailure(exception, cancellationToken))
        {
            LogFailure("extract", exception);
            return context;
        }

        for (var index = 0; index < context.Claims.Count; index++)
        {
            context.Candidates.Add([]);
            context.ScoringCandidates.Add(new Scoring.VSClaimCandidatesModel { Candidates = new List<Scoring.VSClaimCandidateModel>() });
        }

        if (context.Claims.Count == 0)
        {
            return context;
        }

        try
        {
            var result = await memoryClient.SearchAsync(new Memory.SearchRequest
            {
                Texts = context.Claims.Select(claim => claim.Text).ToList()
            }, cancellationToken).ConfigureAwait(false);
            var results = result?.Results?.ToList();
            if (results is null || results.Count != context.Claims.Count)
            {
                throw new InvalidDataException("The claim search response is invalid.");
            }

            for (var index = 0; index < results.Count; index++)
            {
                var candidates = results[index]?.Candidates?.ToList();
                if (candidates is null || candidates.Count > ValidationInputLimits.MaximumCandidatesPerClaim
                    || candidates.Any(candidate => !IsValidCandidate(candidate))
                    || candidates.Select(candidate => candidate.Id).Distinct().Count() != candidates.Count)
                {
                    throw new InvalidDataException("The claim search response is invalid.");
                }

                context.Candidates[index].AddRange(candidates);
            }

            var sourceAnswers = await LoadSourceAnswersAsync(
                userId, context.Candidates.SelectMany(candidates => candidates)
                    .Select(candidate => candidate.CreatedInStepId).Distinct().ToList(),
                cancellationToken).ConfigureAwait(false);
            SelectScoringCandidates(context, sourceAnswers);
        }
        catch (Exception exception) when (IsOptionalFailure(exception, cancellationToken))
        {
            LogFailure("search", exception);
            foreach (var candidates in context.Candidates)
            {
                candidates.Clear();
            }

            foreach (var candidates in context.ScoringCandidates)
            {
                candidates.Candidates.Clear();
            }

            context.SourceAnswers.Clear();
            context.IncompleteCandidates.Clear();
        }

        return context;
    }

    public async Task ApplyAsync(
        ClaimMemoryContext context, Guid validationId, Guid stepId,
        Scoring.VSScoreStepResponse response, CancellationToken cancellationToken)
    {
        // The step is already saved and the user waits only for these writes, so they share one time
        // limit. Writes that it cuts off are logged and skipped like any other failed write.
        using var writeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        writeLimit.CancelAfter(TimeSpan.FromSeconds(settings.Value.TimeoutSeconds));

        var create = new List<Memory.ClaimModel>();
        var judgments = response.PairJudgments?.ToList() ?? [];
        for (var index = 0; index < context.Claims.Count; index++)
        {
            if (context.IncompleteCandidates.Contains(index)
                || !TryMapClaim(context.Claims[index], validationId, stepId, out var claim))
            {
                continue;
            }

            var candidates = context.Candidates[index];
            if (candidates.Count == 0)
            {
                create.Add(claim);
                continue;
            }

            var matching = new List<(Memory.ClaimCandidateModel Candidate, Scoring.VSClaimVerdict Verdict)>();
            foreach (var candidate in candidates)
            {
                var verdicts = judgments.Where(judgment => judgment is not null
                        && judgment.NewClaimIndex == index && judgment.CandidateId == candidate.Id)
                    .Select(judgment => judgment.Verdict).Distinct().ToList();
                if (verdicts.Count != 1 || !Enum.IsDefined(verdicts[0]))
                {
                    matching.Clear();
                    break;
                }

                matching.Add((candidate, verdicts[0]));
            }

            if (matching.Count != candidates.Count)
            {
                continue;
            }

            var selected = matching.OrderBy(item => VerdictPriority(item.Verdict))
                .ThenByDescending(item => item.Candidate.Similarity)
                .ThenBy(item => item.Candidate.Id).First();
            if (selected.Verdict == Scoring.VSClaimVerdict.Same)
            {
                await TryWriteAsync(() => memoryClient.SeenAsync(
                    new Memory.SeenRequest { Id = selected.Candidate.Id }, writeLimit.Token), cancellationToken).ConfigureAwait(false);
            }
            else if (selected.Verdict == Scoring.VSClaimVerdict.Updated)
            {
                await TryWriteAsync(() => memoryClient.SupersedeAsync(new Memory.SupersedeRequest
                {
                    ExistingClaimId = selected.Candidate.Id,
                    Claim = claim
                }, writeLimit.Token), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                create.Add(claim);
            }
        }

        if (create.Count > 0)
        {
            await TryWriteAsync(() => memoryClient.CreateAsync(
                new Memory.CreateRequest { Claims = create }, writeLimit.Token), cancellationToken).ConfigureAwait(false);
        }

        if (response.IsFinal && response.Score < settings.Value.RefuteScoreThreshold)
        {
            await TryWriteAsync(() => memoryClient.RefuteByValidationAsync(
                new Memory.RefuteByValidationRequest { ValidationId = validationId }, writeLimit.Token), cancellationToken).ConfigureAwait(false);
        }
    }

    private bool TryMapClaim(
        Scoring.VSExtractedClaimModel extractedClaim, Guid validationId, Guid stepId, out Memory.ClaimModel claim)
    {
        try
        {
            claim = ClaimMemoryMapper.ToMemoryClaim(extractedClaim, validationId, stepId);
            return true;
        }
        catch (InvalidDataException exception)
        {
            LogFailure("map", exception);
            claim = null!;
            return false;
        }
    }

    private async Task<Dictionary<Guid, Scoring.VSSourceAnswerModel>> LoadSourceAnswersAsync(
        Guid userId, List<Guid> stepIds, CancellationToken cancellationToken)
    {
        if (stepIds.Count == 0)
        {
            return [];
        }

        var steps = await dbContext.ValidationSteps.AsNoTracking()
            // A pending follow-up step has no answer yet and therefore cannot be the source of a claim.
            .Where(step => stepIds.Contains(step.Id) && step.Validation.UserId == userId && step.UserAnswer != null)
            .Select(step => new
            {
                step.Id,
                step.Inquiry,
                UserAnswer = step.UserAnswer!,
                step.Validation.Question,
                step.Validation.InitialAnswer,
                IsFirstStep = !step.Validation.Steps.Any(other => other.Sequence < step.Sequence)
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return steps.ToDictionary(step => step.Id, step => new Scoring.VSSourceAnswerModel
        {
            Id = step.Id,
            Inquiry = step.IsFirstStep ? step.Question : step.Inquiry,
            Answer = step.IsFirstStep ? step.InitialAnswer : step.UserAnswer
        });
    }

    private void SelectScoringCandidates(ClaimMemoryContext context, Dictionary<Guid, Scoring.VSSourceAnswerModel> sourceAnswers)
    {
        var remainingClaimCharacters = ValidationInputLimits.MaximumClaimPromptCharacters
            - context.Claims.Sum(claim => claim.Text.Length);
        var remainingSourceAnswerCharacters = ValidationInputLimits.MaximumSourceAnswerPromptCharacters;
        var includedSourceAnswerIds = new HashSet<Guid>();
        var ordered = context.Candidates.SelectMany((candidates, index) =>
                candidates.Select(candidate => (Index: index, Candidate: candidate)))
            .OrderByDescending(item => item.Candidate.Similarity)
            .ThenBy(item => item.Index)
            .ThenBy(item => item.Candidate.Id);
        foreach (var item in ordered)
        {
            var stepId = item.Candidate.CreatedInStepId;
            if (!sourceAnswers.TryGetValue(stepId, out var sourceAnswer))
            {
                logger.LogWarning("The source answer of claim {ClaimId} was not found.", item.Candidate.Id);
                context.IncompleteCandidates.Add(item.Index);
                continue;
            }

            if (!IsValidSourceAnswer(sourceAnswer))
            {
                logger.LogWarning("The source answer of claim {ClaimId} exceeds the allowed length.", item.Candidate.Id);
                context.IncompleteCandidates.Add(item.Index);
                continue;
            }

            var textLength = item.Candidate.Text.Length;
            var sourceAnswerLength = includedSourceAnswerIds.Contains(stepId)
                ? 0
                : sourceAnswer.Inquiry.Length + sourceAnswer.Answer.Length;
            if (textLength > remainingClaimCharacters || sourceAnswerLength > remainingSourceAnswerCharacters)
            {
                context.IncompleteCandidates.Add(item.Index);
                continue;
            }

            if (includedSourceAnswerIds.Add(stepId))
            {
                context.SourceAnswers.Add(sourceAnswer);
            }

            context.ScoringCandidates[item.Index].Candidates.Add(ClaimMemoryMapper.ToScoringCandidate(item.Candidate));
            remainingClaimCharacters -= textLength;
            remainingSourceAnswerCharacters -= sourceAnswerLength;
        }
    }

    private async Task TryWriteAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception) when (IsOptionalFailure(exception, cancellationToken))
        {
            LogFailure("write", exception);
        }
    }

    private static bool IsOptionalFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException or InvalidDataException
            or Scoring.ApiException or Memory.ApiException
        || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested;

    private void LogFailure(string operation, Exception exception) =>
        logger.LogWarning("Claim memory {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);

    private static bool IsValidClaim(Scoring.VSExtractedClaimModel? claim) =>
        claim is not null && Enum.IsDefined(claim.Category) && Enum.IsDefined(claim.Subject)
        && !string.IsNullOrWhiteSpace(claim.Text) && claim.Text.Length <= ValidationInputLimits.MaximumClaimTextCharacters
        && (claim.ValidFrom is null || claim.ValidTo is null || claim.ValidFrom <= claim.ValidTo);

    private static bool IsValidCandidate(Memory.ClaimCandidateModel? candidate) =>
        candidate is not null && candidate.Id != Guid.Empty && candidate.CreatedInStepId != Guid.Empty
        && Enum.IsDefined(candidate.Category)
        && Enum.IsDefined(candidate.Subject) && !string.IsNullOrWhiteSpace(candidate.Text)
        && candidate.Text.Length <= ValidationInputLimits.MaximumClaimTextCharacters
        && double.IsFinite(candidate.Similarity) && candidate.Similarity is >= -1 and <= 1
        && (candidate.ValidFrom is null || candidate.ValidTo is null || candidate.ValidFrom <= candidate.ValidTo);

    private static bool IsValidSourceAnswer(Scoring.VSSourceAnswerModel sourceAnswer) =>
        !string.IsNullOrWhiteSpace(sourceAnswer.Inquiry)
        && sourceAnswer.Inquiry.Length <= Math.Max(
            ValidationInputLimits.MaximumQuestionCharacters, ValidationInputLimits.MaximumInquiryCharacters)
        && !string.IsNullOrWhiteSpace(sourceAnswer.Answer)
        && sourceAnswer.Answer.Length <= Math.Max(
            ValidationInputLimits.MaximumInitialAnswerCharacters, ValidationInputLimits.MaximumUserAnswerCharacters);

    private static int VerdictPriority(Scoring.VSClaimVerdict verdict) => verdict switch
    {
        Scoring.VSClaimVerdict.Contradicts => 0,
        Scoring.VSClaimVerdict.Updated => 1,
        Scoring.VSClaimVerdict.Same => 2,
        Scoring.VSClaimVerdict.Consistent => 3,
        Scoring.VSClaimVerdict.Unrelated => 4,
        _ => throw new InvalidDataException("The claim judgment is invalid.")
    };
}
