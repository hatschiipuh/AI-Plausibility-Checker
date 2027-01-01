using BusinessService.Api.Clients;
using BusinessService.Api.Clients.ValidationScoringService;
using BusinessService.Api.Contracts;
using BusinessService.Api.Extensions;
using BusinessService.Api.Mappers;
using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace BusinessService.Api.Managers;

public sealed class BusinessServiceManager : IBusinessServiceManager
{
    private const int InitialStepSequence = 1;

    private readonly BusinessDbContext dbContext;
    private readonly IValidationScoringServiceClient validationScoringServiceClient;
    private readonly ClaimMemoryManager claimMemoryManager;
    private readonly UserOperationManager userOperationManager;

    public BusinessServiceManager(
        BusinessDbContext dbContext,
        IValidationScoringServiceClient validationScoringServiceClient,
        ClaimMemoryManager claimMemoryManager,
        UserOperationManager userOperationManager)
    {
        this.dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        this.validationScoringServiceClient = validationScoringServiceClient ?? throw new ArgumentNullException(nameof(validationScoringServiceClient));
        this.claimMemoryManager = claimMemoryManager ?? throw new ArgumentNullException(nameof(claimMemoryManager));
        this.userOperationManager = userOperationManager ?? throw new ArgumentNullException(nameof(userOperationManager));
    }

    public async Task<ValidationModel> CreateValidationAsync(Guid currentUserId, CreateValidationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        ArgumentException.ThrowIfEmpty(currentUserId);

        if (string.IsNullOrWhiteSpace(request.Question) || string.IsNullOrWhiteSpace(request.InitialAnswer))
        {
            throw new ArgumentException("Question and initial answer are required.", nameof(request));
        }

        if (request.Question.Length > ValidationInputLimits.MaximumQuestionCharacters)
        {
            throw new ArgumentException(
                $"Question cannot exceed {ValidationInputLimits.MaximumQuestionCharacters} characters.",
                nameof(request));
        }

        if (request.InitialAnswer.Length > ValidationInputLimits.MaximumInitialAnswerCharacters)
        {
            throw new ArgumentException(
                $"Initial answer cannot exceed {ValidationInputLimits.MaximumInitialAnswerCharacters} characters.",
                nameof(request));
        }

        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            UserId = currentUserId,
            Question = request.Question.Trim(),
            InitialAnswer = request.InitialAnswer.Trim(),
            CreatedAt = DateTime.UtcNow,
            IsCompleted = false
        };

        // The initial step holds the question and the initial answer. It stays pending until ValidateStep scores it.
        validation.Steps.Add(new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = InitialStepSequence,
            CreatedAt = validation.CreatedAt,
            Inquiry = validation.Question,
            UserAnswer = validation.InitialAnswer
        });

        dbContext.Validations.Add(validation);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return ValidationMapper.ToModel(validation);
    }

    public async Task<IReadOnlyList<ValidationListItemModel>> GetValidationsForCurrentUserAsync(Guid currentUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(currentUserId);

        var userExists = await dbContext.Users.AnyAsync(u => u.Id == currentUserId, cancellationToken).ConfigureAwait(false);
        if (!userExists)
        {
            throw new KeyNotFoundException("User not found.");
        }

        var items = await dbContext.Validations
            .Where(v => v.UserId == currentUserId)
            .OrderByDescending(v => v.CreatedAt)
            .ProjectToListItemModels()
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        return items;
    }

    public async Task<ValidationDetailsModel> GetValidationDetailsAsync(Guid currentUserId, Guid validationId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(validationId);

        var validation = await dbContext.Validations
            .Include(v => v.Steps)
            .FirstOrDefaultAsync(v => v.Id == validationId && v.UserId == currentUserId, cancellationToken).ConfigureAwait(false);

        if (validation is null)
        {
            throw new KeyNotFoundException("Validation not found.");
        }

        return ValidationMapper.ToDetailsModel(validation);
    }

    public async Task<ValidateStepResponse> ValidateStepAsync(Guid currentUserId, Guid validationId, ValidateStepRequest request, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(validationId);

        ArgumentNullException.ThrowIfNull(request);

        ArgumentException.ThrowIfEmpty(request.StepId);

        if (request.UserAnswer?.Length > ValidationInputLimits.MaximumUserAnswerCharacters)
        {
            throw new ArgumentException(
                $"User answer cannot exceed {ValidationInputLimits.MaximumUserAnswerCharacters} characters.",
                nameof(request));
        }

        using var operation = await userOperationManager.AcquireAsync(currentUserId, cancellationToken).ConfigureAwait(false);
        var validation = await dbContext.Validations
            .Include(v => v.Steps)
            .FirstOrDefaultAsync(v => v.Id == validationId && v.UserId == currentUserId, cancellationToken).ConfigureAwait(false);

        if (validation is null)
        {
            throw new KeyNotFoundException("Validation not found.");
        }

        if (validation.Question.Length > ValidationInputLimits.MaximumQuestionCharacters
            || validation.InitialAnswer.Length > ValidationInputLimits.MaximumInitialAnswerCharacters)
        {
            throw new ArgumentException("The stored question or initial answer exceeds the allowed length.");
        }

        if (validation.IsCompleted)
        {
            throw new ConflictException("Validation is already completed.");
        }

        var step = validation.Steps.FirstOrDefault(existingStep => existingStep.Id == request.StepId);
        if (step is null)
        {
            throw new KeyNotFoundException("Validation step not found.");
        }

        // A repeated request for the same step, for example a retry after a lost response, must not score it twice.
        if (step.Score is not null)
        {
            throw new ConflictException("Validation step is already scored.");
        }

        var userAnswer = ResolveUserAnswer(step, request);

        // The scored steps and the pending step form the conversation. Its first step is the initial answer.
        var inquiries = validation.Steps
            .Where(existingStep => existingStep.Score is not null || existingStep.Id == step.Id)
            .OrderBy(existingStep => existingStep.Sequence)
            .Skip(1)
            .Select(existingStep => new VSInquiryModel
            {
                Inquiry = existingStep.Inquiry,
                UserAnswer = existingStep.Id == step.Id ? userAnswer : existingStep.UserAnswer
            })
            .ToList();

        if (inquiries.Count > ValidationInputLimits.MaximumFollowUpQuestions)
        {
            throw new ArgumentException(
                $"A validation cannot contain more than {ValidationInputLimits.MaximumFollowUpQuestions} follow-up questions.",
                nameof(request));
        }

        var totalPromptInputCharacters =
            (long)validation.Question.Length
            + validation.InitialAnswer.Length
            + inquiries.Sum(inquiry => (long)inquiry.Inquiry.Length + inquiry.UserAnswer.Length);

        if (totalPromptInputCharacters > ValidationInputLimits.MaximumPromptInputCharacters)
        {
            throw new ArgumentException(
                $"The validation prompt cannot exceed {ValidationInputLimits.MaximumPromptInputCharacters} characters.",
                nameof(request));
        }

        var claimMemory = await claimMemoryManager.PrepareAsync(
            currentUserId, validation.Question, validation.InitialAnswer, inquiries, cancellationToken).ConfigureAwait(false);
        var aiRequest = new VSScoreStepRequest
        {
            ValidationId = validation.Id,
            Question = validation.Question,
            InitialAnswer = validation.InitialAnswer,
            Inquiries = inquiries,
            NewClaims = claimMemory.Claims,
            Candidates = claimMemory.ScoringCandidates,
            SourceAnswers = claimMemory.SourceAnswers
        };

        var aiResponse = await validationScoringServiceClient.ScoreStepAsync(aiRequest, cancellationToken).ConfigureAwait(false);
        var nextStep = aiResponse.IsFinal ? null : CreatePendingStep(validation.Id, step.Sequence + 1, aiResponse.NextInquiry);

        step.UserAnswer = userAnswer;
        step.Score = aiResponse.Score;
        step.AiExplanation = aiResponse.AiExplanation;
        step.IsFinal = aiResponse.IsFinal;

        if (nextStep is null)
        {
            validation.IsCompleted = true;
        }
        else
        {
            // Added through the DbSet: a step with a preset key that is only attached to the
            // tracked validation would be treated as an existing row and updated instead of inserted.
            dbContext.ValidationSteps.Add(nextStep);
        }

        // The answer, its score, and the next pending step are saved together.
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await claimMemoryManager.ApplyAsync(claimMemory, validation.Id, step.Id, aiResponse, cancellationToken).ConfigureAwait(false);

        return new ValidateStepResponse
        {
            ValidationId = validation.Id,
            IsCompleted = validation.IsCompleted,
            Score = aiResponse.Score,
            AiExplanation = aiResponse.AiExplanation,
            NextInquiry = nextStep?.Inquiry,
            NextStepId = nextStep?.Id
        };
    }

    // The initial step already stores its answer. A follow-up step receives its answer with the request.
    private static string ResolveUserAnswer(ValidationStep step, ValidateStepRequest request)
    {
        if (step.UserAnswer is not null)
        {
            if (!string.IsNullOrWhiteSpace(request.UserAnswer))
            {
                throw new ArgumentException("The validation step already contains its answer.", nameof(request));
            }

            return step.UserAnswer;
        }

        if (string.IsNullOrWhiteSpace(request.UserAnswer))
        {
            throw new ArgumentException("User answer is required.", nameof(request));
        }

        return request.UserAnswer.Trim();
    }

    // Without a stored follow-up inquiry an unfinished validation could never be continued.
    private static ValidationStep CreatePendingStep(Guid validationId, int sequence, string? inquiry)
    {
        if (string.IsNullOrWhiteSpace(inquiry) || inquiry.Length > ValidationInputLimits.MaximumInquiryCharacters)
        {
            throw new HttpRequestException("The scoring response contains no valid follow-up inquiry.");
        }

        return new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validationId,
            Sequence = sequence,
            CreatedAt = DateTime.UtcNow,
            Inquiry = inquiry.Trim()
        };
    }
}
