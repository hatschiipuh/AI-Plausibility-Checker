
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
    public async Task ValidateStepAsync_CompletesValidation_WhenAiMarksFinal()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);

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
            Inquiry = "Provide more context",
            UserAnswer = "Here is the detail"
        };

        var response = await manager.ValidateStepAsync(validation.UserId, validation.Id, request, CancellationToken.None);

        Assert.True(response.IsCompleted);
        Assert.Equal(aiResponse.Score, response.Score);
        Assert.Equal(aiResponse.AiExplanation, response.AiExplanation);

        var reloaded = await dbContext.Validations
            .Include(v => v.Steps)
            .FirstAsync(v => v.Id == validation.Id, CancellationToken.None);

        Assert.True(reloaded.IsCompleted);
        Assert.Equal(2, reloaded.Steps.Count);
        var step = reloaded.Steps.Single(existingStep => existingStep.Inquiry == request.Inquiry);
        Assert.Equal(aiResponse.Score, step.Score);
        Assert.Equal(aiResponse.AiExplanation, step.AiExplanation);
        Assert.Equal(request.Inquiry, step.Inquiry);
        Assert.Equal(request.UserAnswer, step.UserAnswer);
        Assert.NotNull(capturedRequest);
        var inquiry = Assert.Single(capturedRequest!.Inquiries);
        Assert.Equal(request.Inquiry, inquiry.Inquiry);
        Assert.Equal(request.UserAnswer, inquiry.UserAnswer);
    }

    [Fact]
    public async Task ValidateStepAsync_RejectsEleventhFollowUpBeforeCallingScoringService()
    {
        await using var dbContext = CreateDbContext();
        var validation = await SeedValidationAsync(dbContext);
        var initialStep = validation.Steps.Single();

        for (var index = 0; index < ValidationInputLimits.MaximumFollowUpQuestions; index++)
        {
            dbContext.ValidationSteps.Add(new ValidationStep
            {
                Id = Guid.NewGuid(),
                ValidationId = validation.Id,
                CreatedAt = initialStep.CreatedAt.AddSeconds(index + 1),
                Inquiry = $"Follow-up {index + 1}",
                UserAnswer = "Answer"
            });
        }

        await dbContext.SaveChangesAsync();

        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(
            () => manager.ValidateStepAsync(
                validation.UserId,
                validation.Id,
                new ValidateStepRequest
                {
                    Inquiry = "One more question?",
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

        for (var index = 0; index < 4; index++)
        {
            dbContext.ValidationSteps.Add(new ValidationStep
            {
                Id = Guid.NewGuid(),
                ValidationId = validation.Id,
                CreatedAt = initialStep.CreatedAt.AddSeconds(index + 1),
                Inquiry = new string('q', ValidationInputLimits.MaximumInquiryCharacters),
                UserAnswer = new string('a', ValidationInputLimits.MaximumUserAnswerCharacters)
            });
        }

        await dbContext.SaveChangesAsync();

        var aiClient = new Mock<IValidationScoringServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, aiClient.Object);

        await Assert.ThrowsAsync<ArgumentException>(
            () => manager.ValidateStepAsync(
                validation.UserId,
                validation.Id,
                new ValidateStepRequest
                {
                    Inquiry = "Another question?",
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
            .ReturnsAsync(new VSScoreStepResponse { Score = 0.8, AiExplanation = "Assessment", PairJudgments = [] });
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        memory.Setup(client => client.SearchAsync(It.IsAny<Memory.SearchRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Memory.SearchResponse { Results = [new Memory.SearchResultModel { Candidates = [] }] });
        Memory.CreateRequest? created = null;
        memory.Setup(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Memory.CreateRequest, CancellationToken>((request, _) =>
            {
                Assert.True(dbContext.ValidationSteps.Any(step => step.UserAnswer == "Berlin"));
                created = request;
            })
            .ReturnsAsync(new Memory.CreateResponse { Ids = [Guid.NewGuid()] });
        var claimMemory = new ClaimMemoryManager(
            dbContext, scoring.Object, memory.Object, Options.Create(new ClaimMemorySettings()),
            NullLogger<ClaimMemoryManager>.Instance);
        var manager = new BusinessServiceManager(dbContext, scoring.Object, claimMemory, new UserOperationManager());

        await manager.ValidateStepAsync(validation.UserId, validation.Id,
            new ValidateStepRequest { Inquiry = "Where?", UserAnswer = "Berlin" }, CancellationToken.None);

        memory.Verify(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        var savedStep = dbContext.ValidationSteps.Single(step => step.UserAnswer == "Berlin");
        var claim = Assert.Single(created!.Claims);
        Assert.Equal(savedStep.Id, claim.CreatedInStepId);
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
            new ValidateStepRequest { Inquiry = "Where?", UserAnswer = "Berlin" }, CancellationToken.None));
    }

    private static BusinessServiceManager CreateManager(BusinessDbContext dbContext, IValidationScoringServiceClient scoringClient)
    {
        var claimMemoryManager = new ClaimMemoryManager(
            dbContext, scoringClient, Mock.Of<Memory.IClaimMemoryServiceClient>(),
            Options.Create(new ClaimMemorySettings()), NullLogger<ClaimMemoryManager>.Instance);
        return new BusinessServiceManager(dbContext, scoringClient, claimMemoryManager, new UserOperationManager());
    }

    private static async Task<Validation> SeedValidationAsync(BusinessDbContext dbContext)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "user@example.com",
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
