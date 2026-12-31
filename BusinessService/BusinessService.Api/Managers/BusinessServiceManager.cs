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

        if (string.IsNullOrWhiteSpace(request.Inquiry) || string.IsNullOrWhiteSpace(request.UserAnswer))
        {
            throw new ArgumentException("Inquiry and user answer are required.", nameof(request));
        }

        if (request.Inquiry.Length > ValidationInputLimits.MaximumInquiryCharacters)
        {
            throw new ArgumentException(
                $"Inquiry cannot exceed {ValidationInputLimits.MaximumInquiryCharacters} characters.",
                nameof(request));
        }

        if (request.UserAnswer.Length > ValidationInputLimits.MaximumUserAnswerCharacters)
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

        var step = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            CreatedAt = DateTime.UtcNow,
            Inquiry = request.Inquiry.Trim(),
            UserAnswer = request.UserAnswer.Trim(),
            Score = null,
            AiExplanation = null,
            IsFinal = false
        };

        var orderedSteps = validation.Steps
            .Append(step)
            .DistinctBy(existingStep => existingStep.Id)
            .OrderBy(existingStep => existingStep.CreatedAt)
            .ToList();

        var inquiries = orderedSteps
            .Skip(1)
            .Select(existingStep => new VSInquiryModel
            {
                Inquiry = existingStep.Inquiry,
                UserAnswer = existingStep.UserAnswer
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

        dbContext.ValidationSteps.Add(step);
        step.Score = aiResponse.Score;
        step.AiExplanation = aiResponse.AiExplanation;
        step.IsFinal = aiResponse.IsFinal;

        if (aiResponse.IsFinal)
        {
            validation.IsCompleted = true;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await claimMemoryManager.ApplyAsync(claimMemory, validation.Id, step.Id, aiResponse, cancellationToken).ConfigureAwait(false);

        return new ValidateStepResponse
        {
            ValidationId = validation.Id,
            IsCompleted = validation.IsCompleted,
            Score = aiResponse.Score,
            AiExplanation = aiResponse.AiExplanation,
            NextInquiry = aiResponse.NextInquiry
        };
    }
}
