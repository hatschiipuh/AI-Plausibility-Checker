
using BusinessService.Api.Clients.ValidationScoringService;
using BusinessService.Api.Contracts;
using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Memory = BusinessService.Api.Clients.ClaimMemoryService;
namespace BusinessService.Api.Managers.Tests;

public sealed class BusinessServiceManagerTests
{
    [Fact]
    public async Task CreateValidationAsync_CreatesValidation_ForCurrentUser()
    {
        await using var dbContext = CreateDbContext();
        var manager = CreateManager(dbContext, Mock.Of<IValidationScoringServiceClient>());
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
            DisplayName = "Jane Doe"
        };
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        var request = new CreateValidationRequest
        {
            Question = "Is the answer true?",
            InitialAnswer = "Yes"
        };

        var result = await manager.CreateValidationAsync(user.Id, request, CancellationToken.None);

        Assert.Equal(user.Id, result.UserId);
        Assert.Equal(request.Question, result.Question);
        Assert.Equal(request.InitialAnswer, result.InitialAnswer);
        Assert.Single(dbContext.Validations);
        var initialStep = Assert.Single(dbContext.ValidationSteps);
        Assert.Equal(request.Question, initialStep.Inquiry);
        Assert.Equal(request.InitialAnswer, initialStep.UserAnswer);
        Assert.Null(initialStep.Score);
        Assert.Equal(1, initialStep.Sequence);
        Assert.Equal(initialStep.Id, result.PendingStepId);
    }

    [Fact]
    public async Task CreateValidationAsync_ThrowsArgumentException_WhenCurrentUserIdIsEmpty()
    {
        await using var dbContext = CreateDbContext();
        var manager = CreateManager(dbContext, Mock.Of<IValidationScoringServiceClient>());
        var request = new CreateValidationRequest
        {
            Question = "Is the answer true?",
            InitialAnswer = "Yes"
        };

        await Assert.ThrowsAsync<ArgumentException>(() => manager.CreateValidationAsync(Guid.Empty, request, CancellationToken.None));
    }

    [Fact]
    public async Task CreateValidationAsync_RejectsQuestionLongerThanLimit()
    {
        await using var dbContext = CreateDbContext();
        var manager = CreateManager(dbContext, Mock.Of<IValidationScoringServiceClient>());
        var request = new CreateValidationRequest
        {
            Question = new string('q', ValidationInputLimits.MaximumQuestionCharacters + 1),
            InitialAnswer = "Initial answer"
        };

        await Assert.ThrowsAsync<ArgumentException>(
            () => manager.CreateValidationAsync(Guid.NewGuid(), request, CancellationToken.None));
    }

    [Fact]
    public async Task ValidateStepAsync_ScoresInitialStepAndStoresNextInquiryAsPendingStep()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();

        var aiClient = new Mock<IValidationScoringServiceClient>();
        VSScoreStepRequest? capturedRequest = null;
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .Callback<VSScoreStepRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(new VSScoreStepResponse
            {
                Score = 0.4,
                AiExplanation = "needs detail",
                IsFinal = false,
                NextInquiry = " Where exactly? "
            });

        var manager = CreateManager(dbContext, aiClient.Object);

        var response = await manager.ValidateStepAsync(
            validation.UserId, validation.Id, new ValidateStepRequest { StepId = initialStep.Id }, CancellationToken.None);

        Assert.False(response.IsCompleted);
        Assert.Equal("Where exactly?", response.NextInquiry);
        Assert.Empty(capturedRequest!.Inquiries);
        Assert.Equal(0.4, initialStep.Score);
        Assert.Equal(validation.InitialAnswer, initialStep.UserAnswer);

        var pendingStep = dbContext.ValidationSteps.Single(step => step.Score == null);
        Assert.Equal(pendingStep.Id, response.NextStepId);
        Assert.Equal("Where exactly?", pendingStep.Inquiry);
        Assert.Null(pendingStep.UserAnswer);
        Assert.Equal(initialStep.Sequence + 1, pendingStep.Sequence);
    }

    [Fact]
    public async Task ValidateStepAsync_OrdersInquiriesBySequenceInsteadOfCreationTime()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();
        initialStep.Score = 0.5;

        // The timestamps contradict the sequence, as they would after a clock adjustment.
        dbContext.ValidationSteps.Add(new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 2,
            CreatedAt = initialStep.CreatedAt.AddMinutes(1),
            Inquiry = "First follow-up",
            UserAnswer = "First answer",
            Score = 0.5
        });
        var pendingStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 3,
            CreatedAt = initialStep.CreatedAt.AddSeconds(1),
            Inquiry = "Second follow-up"
        };
        dbContext.ValidationSteps.Add(pendingStep);
        await dbContext.SaveChangesAsync();

        var aiClient = new Mock<IValidationScoringServiceClient>();
        VSScoreStepRequest? capturedRequest = null;
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .Callback<VSScoreStepRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(new VSScoreStepResponse { Score = 0.5, AiExplanation = "Assessment", NextInquiry = "Third follow-up" });
        var manager = CreateManager(dbContext, aiClient.Object);

        var response = await manager.ValidateStepAsync(
            validation.UserId,
            validation.Id,
            new ValidateStepRequest { StepId = pendingStep.Id, UserAnswer = "Second answer" },
            CancellationToken.None);

        Assert.Equal(["First follow-up", "Second follow-up"], capturedRequest!.Inquiries.Select(inquiry => inquiry.Inquiry));
        var nextStep = dbContext.ValidationSteps.Single(step => step.Id == response.NextStepId);
        Assert.Equal(4, nextStep.Sequence);
    }

    [Fact]
    public async Task ValidateStepAsync_CompletesValidation_WhenAiMarksFinal()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var pendingStep = await AddPendingFollowUpAsync(dbContext, validation, "Provide more context");

        var aiResponse = new VSScoreStepResponse
        {
            Score = 0.82,
            AiExplanation = "looks convincing",
            IsFinal = true,
            NextInquiry = null
        };

        var aiClient = new Mock<IValidationScoringServiceClient>();
        VSScoreStepRequest? capturedRequest = null;
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .Callback<VSScoreStepRequest, CancellationToken>((request, _) => capturedRequest = request)
            .ReturnsAsync(aiResponse);

        var manager = CreateManager(dbContext, aiClient.Object);
        var request = new ValidateStepRequest
        {
            StepId = pendingStep.Id,
            UserAnswer = " Here is the detail "
        };

        var response = await manager.ValidateStepAsync(validation.UserId, validation.Id, request, CancellationToken.None);

        Assert.True(response.IsCompleted);
        Assert.Equal(aiResponse.Score, response.Score);
        Assert.Equal(aiResponse.AiExplanation, response.AiExplanation);
        Assert.Null(response.NextInquiry);
        Assert.Null(response.NextStepId);

        var reloaded = await dbContext.Validations
            .Include(v => v.Steps)
            .FirstAsync(v => v.Id == validation.Id, CancellationToken.None);

        Assert.True(reloaded.IsCompleted);
        Assert.Equal(2, reloaded.Steps.Count);
        var step = reloaded.Steps.Single(existingStep => existingStep.Id == pendingStep.Id);
        Assert.Equal(aiResponse.Score, step.Score);
        Assert.Equal(aiResponse.AiExplanation, step.AiExplanation);
        Assert.True(step.IsFinal);
        Assert.Equal("Provide more context", step.Inquiry);
        Assert.Equal("Here is the detail", step.UserAnswer);
        Assert.NotNull(capturedRequest);
        var inquiry = Assert.Single(capturedRequest!.Inquiries);
        Assert.Equal("Provide more context", inquiry.Inquiry);
        Assert.Equal("Here is the detail", inquiry.UserAnswer);
    }

    [Fact]
    public async Task ValidateStepAsync_ThrowsConflictException_WhenStepIsAlreadyScored()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var pendingStep = await AddPendingFollowUpAsync(dbContext, validation, "Where?");
        var aiClient = new Mock<IValidationScoringServiceClient>();
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VSScoreStepResponse { Score = 0.5, AiExplanation = "Assessment", NextInquiry = "Since when?" });
        var manager = CreateManager(dbContext, aiClient.Object);
        var request = new ValidateStepRequest { StepId = pendingStep.Id, UserAnswer = "Berlin" };

        await manager.ValidateStepAsync(validation.UserId, validation.Id, request, CancellationToken.None);

        // A retry after a lost response repeats the same request.
        await Assert.ThrowsAsync<ConflictException>(
            () => manager.ValidateStepAsync(validation.UserId, validation.Id, request, CancellationToken.None));

        aiClient.Verify(
            client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(3, dbContext.ValidationSteps.Count());
        Assert.Single(dbContext.ValidationSteps, step => step.UserAnswer == "Berlin");
    }

    [Fact]
    public async Task ValidateStepAsync_ThrowsKeyNotFoundException_WhenStepBelongsToAnotherValidation()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var otherValidation = await SeedValidationAsync(dbContext);
        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => manager.ValidateStepAsync(
            validation.UserId,
            validation.Id,
            new ValidateStepRequest { StepId = otherValidation.Steps.Single().Id },
            CancellationToken.None));

        aiClient.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task ValidateStepAsync_RejectsFollowUpStepWithoutAnswer(string? userAnswer)
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var pendingStep = await AddPendingFollowUpAsync(dbContext, validation, "Where?");
        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(() => manager.ValidateStepAsync(
            validation.UserId,
            validation.Id,
            new ValidateStepRequest { StepId = pendingStep.Id, UserAnswer = userAnswer },
            CancellationToken.None));

        aiClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ValidateStepAsync_RejectsAnswerForInitialStep()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(() => manager.ValidateStepAsync(
            validation.UserId,
            validation.Id,
            new ValidateStepRequest { StepId = validation.Steps.Single().Id, UserAnswer = "Another answer" },
            CancellationToken.None));

        aiClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ValidateStepAsync_LeavesStepPending_WhenScoringFails()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var pendingStep = await AddPendingFollowUpAsync(dbContext, validation, "Where?");
        var aiClient = new Mock<IValidationScoringServiceClient>();
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("unavailable"));
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<HttpRequestException>(() => manager.ValidateStepAsync(
            validation.UserId,
            validation.Id,
            new ValidateStepRequest { StepId = pendingStep.Id, UserAnswer = "Berlin" },
            CancellationToken.None));

        Assert.False(dbContext.ChangeTracker.HasChanges());
        Assert.Null(pendingStep.UserAnswer);
        Assert.Null(pendingStep.Score);
        Assert.Equal(2, dbContext.ValidationSteps.Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task ValidateStepAsync_RejectsNonFinalScoringResponseWithoutNextInquiry(string? nextInquiry)
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();
        var aiClient = new Mock<IValidationScoringServiceClient>();
        aiClient
            .Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VSScoreStepResponse { Score = 0.5, AiExplanation = "Assessment", IsFinal = false, NextInquiry = nextInquiry });
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<HttpRequestException>(() => manager.ValidateStepAsync(
            validation.UserId, validation.Id, new ValidateStepRequest { StepId = initialStep.Id }, CancellationToken.None));

        Assert.False(dbContext.ChangeTracker.HasChanges());
        Assert.Null(initialStep.Score);
        Assert.Single(dbContext.ValidationSteps);
    }

    [Fact]
    public async Task ValidateStepAsync_RejectsEleventhFollowUpBeforeCallingScoringService()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();
        initialStep.Score = 0.5;

        for (var index = 0; index < ValidationInputLimits.MaximumFollowUpQuestions; index++)
        {
            dbContext.ValidationSteps.Add(new ValidationStep
            {
                Id = Guid.NewGuid(),
                ValidationId = validation.Id,
                Sequence = index + 2,
                CreatedAt = initialStep.CreatedAt.AddSeconds(index + 1),
                Inquiry = $"Follow-up {index + 1}",
                UserAnswer = "Answer",
                Score = 0.5
            });
        }

        var pendingStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = ValidationInputLimits.MaximumFollowUpQuestions + 2,
            CreatedAt = initialStep.CreatedAt.AddMinutes(1),
            Inquiry = "One more question?"
        };
        dbContext.ValidationSteps.Add(pendingStep);
        await dbContext.SaveChangesAsync();

        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(
            () => manager.ValidateStepAsync(
                validation.UserId,
                validation.Id,
                new ValidateStepRequest
                {
                    StepId = pendingStep.Id,
                    UserAnswer = "One more answer"
                },
                CancellationToken.None));

        aiClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ValidateStepAsync_RejectsPromptHistoryOverCharacterLimitBeforeCallingScoringService()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();
        initialStep.Score = 0.5;

        for (var index = 0; index < 4; index++)
        {
            dbContext.ValidationSteps.Add(new ValidationStep
            {
                Id = Guid.NewGuid(),
                ValidationId = validation.Id,
                Sequence = index + 2,
                CreatedAt = initialStep.CreatedAt.AddSeconds(index + 1),
                Inquiry = new string('q', ValidationInputLimits.MaximumInquiryCharacters),
                UserAnswer = new string('a', ValidationInputLimits.MaximumUserAnswerCharacters),
                Score = 0.5
            });
        }

        var pendingStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 6,
            CreatedAt = initialStep.CreatedAt.AddMinutes(1),
            Inquiry = "Another question?"
        };
        dbContext.ValidationSteps.Add(pendingStep);
        await dbContext.SaveChangesAsync();

        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(
            () => manager.ValidateStepAsync(
                validation.UserId,
                validation.Id,
                new ValidateStepRequest
                {
                    StepId = pendingStep.Id,
                    UserAnswer = "Another answer"
                },
                CancellationToken.None));

        aiClient.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ValidateStepAsync_SavesStepBeforeWritingClaims()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var pendingStep = await AddPendingFollowUpAsync(dbContext, validation, "Where?");
        var scoring = new Mock<IValidationScoringServiceClient>();
        scoring.Setup(client => client.ExtractClaimsAsync(It.IsAny<VSExtractClaimsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VSExtractClaimsResponse
            {
                Claims =
                [
                    new VSExtractedClaimModel
                    {
                        Category = VSClaimCategory.Location,
                        Subject = VSClaimSubject.Self,
                        Text = "User lives in Berlin"
                    }
                ]
            });
        scoring.Setup(client => client.ScoreStepAsync(It.IsAny<VSScoreStepRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VSScoreStepResponse
            {
                Score = 0.8,
                AiExplanation = "Assessment",
                NextInquiry = "Since when?",
                PairJudgments = []
            });
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        memory.Setup(client => client.SearchAsync(It.IsAny<Memory.SearchRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Memory.SearchResponse { Results = [new Memory.SearchResultModel { Candidates = [] }] });
        Memory.CreateRequest? created = null;
        memory.Setup(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Memory.CreateRequest, CancellationToken>((request, _) =>
            {
                Assert.False(dbContext.ChangeTracker.HasChanges());
                Assert.True(dbContext.ValidationSteps.Any(step => step.UserAnswer == "Berlin" && step.Score == 0.8));
                created = request;
            })
            .ReturnsAsync(new Memory.CreateResponse { Ids = [Guid.NewGuid()] });
        var claimMemory = new ClaimMemoryManager(
            dbContext, scoring.Object, memory.Object, Options.Create(new ClaimMemorySettings()),
            NullLogger<ClaimMemoryManager>.Instance);
        var manager = new BusinessServiceManager(dbContext, scoring.Object, claimMemory, new UserOperationManager());

        await manager.ValidateStepAsync(validation.UserId, validation.Id,
            new ValidateStepRequest { StepId = pendingStep.Id, UserAnswer = "Berlin" }, CancellationToken.None);

        memory.Verify(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        var claim = Assert.Single(created!.Claims);
        Assert.Equal(pendingStep.Id, claim.CreatedInStepId);
        Assert.Equal(validation.Id, claim.CreatedInValidationId);
    }

    [Fact]
    public async Task ValidateStepAsync_ThrowsConflictException_WhenValidationIsCompleted()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        validation.IsCompleted = true;
        await dbContext.SaveChangesAsync();
        var manager = CreateManager(dbContext, Mock.Of<IValidationScoringServiceClient>());

        await Assert.ThrowsAsync<ConflictException>(() => manager.ValidateStepAsync(validation.UserId, validation.Id,
            new ValidateStepRequest { StepId = validation.Steps.Single().Id }, CancellationToken.None));
    }

    private static BusinessServiceManager CreateManager(BusinessDbContext dbContext, IValidationScoringServiceClient scoringClient)
    {
        var claimMemoryManager = new ClaimMemoryManager(
            dbContext, scoringClient, Mock.Of<Memory.IClaimMemoryServiceClient>(),
            Options.Create(new ClaimMemorySettings()), NullLogger<ClaimMemoryManager>.Instance);
        return new BusinessServiceManager(dbContext, scoringClient, claimMemoryManager, new UserOperationManager());
    }

    // Scores the initial step and adds the follow-up inquiry that is waiting for the user's answer.
    private static async Task<ValidationStep> AddPendingFollowUpAsync(
        BusinessDbContext dbContext, Validation validation, string inquiry)
    {
        var initialStep = validation.Steps.Single();
        initialStep.Score = 0.5;
        var pendingStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = initialStep.Sequence + 1,
            CreatedAt = initialStep.CreatedAt.AddSeconds(1),
            Inquiry = inquiry
        };
        dbContext.ValidationSteps.Add(pendingStep);
        await dbContext.SaveChangesAsync();

        return pendingStep;
    }

    private static async Task<Validation> SeedValidationAsync(BusinessDbContext dbContext)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = $"{Guid.NewGuid()}@example.com",
            DisplayName = "Existing User"
        };

        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Question = "Initial question?",
            InitialAnswer = "Initial answer",
            CreatedAt = DateTime.UtcNow,
            IsCompleted = false
        };
        validation.Steps.Add(new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 1,
            CreatedAt = validation.CreatedAt,
            Inquiry = validation.Question,
            UserAnswer = validation.InitialAnswer
        });

        dbContext.Users.Add(user);
        dbContext.Validations.Add(validation);
        await dbContext.SaveChangesAsync();

        return validation;
    }

    private static BusinessDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BusinessDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BusinessDbContext(options);
    }
}
