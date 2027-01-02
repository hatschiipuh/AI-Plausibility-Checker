using System.Diagnostics;
using BusinessService.Api.Contracts;
using BusinessService.Api.Managers;
using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Memory = BusinessService.Api.Clients.ClaimMemoryService;
using Scoring = BusinessService.Api.Clients.ValidationScoringService;

namespace BusinessService.Api.Managers.Tests;

public sealed class ClaimMemoryManagerTests
{
    [Fact]
    public async Task ExtractionReceivesTheWholeConversation()
    {
        await using var dbContext = CreateDbContext();
        var scoring = new Mock<Scoring.IValidationScoringServiceClient>();
        Scoring.VSExtractClaimsRequest? request = null;
        scoring.Setup(client => client.ExtractClaimsAsync(It.IsAny<Scoring.VSExtractClaimsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Scoring.VSExtractClaimsRequest, CancellationToken>((value, _) => request = value)
            .ReturnsAsync(new Scoring.VSExtractClaimsResponse { Claims = [] });
        var manager = CreateManager(dbContext, scoring.Object, Mock.Of<Memory.IClaimMemoryServiceClient>());

        await manager.PrepareAsync(Guid.NewGuid(), "Question", "Initial answer",
            [new Scoring.VSInquiryModel { Inquiry = "And before?", UserAnswer = "Hamburg." }], CancellationToken.None);

        Assert.NotNull(request);
        Assert.Equal("Question", request.Question);
        Assert.Equal("Initial answer", request.InitialAnswer);
        var inquiry = Assert.Single(request.Inquiries);
        Assert.Equal("And before?", inquiry.Inquiry);
        Assert.Equal("Hamburg.", inquiry.UserAnswer);
    }

    [Fact]
    public async Task ExtractionFailureReturnsEmptyContext()
    {
        await using var dbContext = CreateDbContext();
        var scoring = new Mock<Scoring.IValidationScoringServiceClient>();
        scoring.Setup(client => client.ExtractClaimsAsync(It.IsAny<Scoring.VSExtractClaimsRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("unavailable"));
        var manager = CreateManager(dbContext, scoring.Object, Mock.Of<Memory.IClaimMemoryServiceClient>());

        var context = await manager.PrepareAsync(Guid.NewGuid(), "Question", "Answer", [], CancellationToken.None);
        Assert.Empty(context.Claims);
        Assert.Empty(context.ScoringCandidates);
        Assert.Empty(context.SourceAnswers);
    }

    [Fact]
    public async Task CandidatesReferenceOriginalAnswersOfTheirSteps()
    {
        await using var dbContext = CreateDbContext();
        var seeded = await SeedValidationAsync(dbContext, "Ich wohne in Berlin.", "Seit 2019 in München.");
        var first = Candidate(0.9, seeded.FirstStepId);
        var second = Candidate(0.8, seeded.SecondStepId);
        var manager = CreateManager(dbContext, ExtractingScoringClient(), SearchingMemoryClient(first, second).Object);

        var context = await manager.PrepareAsync(seeded.UserId, "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Empty(context.IncompleteCandidates);
        var candidates = Assert.Single(context.ScoringCandidates).Candidates;
        Assert.Equal([seeded.FirstStepId, seeded.SecondStepId], candidates.Select(candidate => candidate.SourceAnswerId));
        Assert.Equal("Ich wohne in Berlin.", context.SourceAnswers.Single(answer => answer.Id == seeded.FirstStepId).Answer);
        Assert.Equal("Seit 2019 in München.", context.SourceAnswers.Single(answer => answer.Id == seeded.SecondStepId).Answer);
    }

    [Fact]
    public async Task FirstStepSourceAnswerIsTheStoredInitialAnswer()
    {
        await using var dbContext = CreateDbContext();
        var seeded = await SeedValidationAsync(dbContext, "Initial answer.", "Follow-up answer.", firstStepAnswer: "Different first step answer.");
        var manager = CreateManager(dbContext, ExtractingScoringClient(), SearchingMemoryClient(Candidate(0.9, seeded.FirstStepId)).Object);

        var context = await manager.PrepareAsync(seeded.UserId, "Question", "Answer", FollowUp(), CancellationToken.None);

        var sourceAnswer = Assert.Single(context.SourceAnswers);
        Assert.Equal("Initial answer.", sourceAnswer.Answer);
        Assert.Equal("Where do you live?", sourceAnswer.Inquiry);
    }

    [Fact]
    public async Task SourceAnswersAreResolvedWithSqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var dbContext = new BusinessDbContext(
            new DbContextOptionsBuilder<BusinessDbContext>().UseSqlite(connection).Options);
        await dbContext.Database.EnsureCreatedAsync();
        var seeded = await SeedValidationAsync(dbContext, "Initial answer.", "Follow-up answer.", firstStepAnswer: "First step.");
        var manager = CreateManager(dbContext, ExtractingScoringClient(), SearchingMemoryClient(
            Candidate(0.9, seeded.FirstStepId), Candidate(0.8, seeded.SecondStepId)).Object);

        var context = await manager.PrepareAsync(seeded.UserId, "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Equal("Initial answer.", context.SourceAnswers.Single(answer => answer.Id == seeded.FirstStepId).Answer);
        var followUp = context.SourceAnswers.Single(answer => answer.Id == seeded.SecondStepId);
        Assert.Equal("Follow-up answer.", followUp.Answer);
        Assert.Equal("Since when?", followUp.Inquiry);
        Assert.Equal("Where do you live?", context.SourceAnswers.Single(answer => answer.Id == seeded.FirstStepId).Inquiry);
    }

    [Fact]
    public async Task CandidatesSharingAStepSendTheSourceAnswerOnce()
    {
        await using var dbContext = CreateDbContext();
        var seeded = await SeedValidationAsync(dbContext, "Initial answer.", "Follow-up answer.");
        var manager = CreateManager(dbContext, ExtractingScoringClient(), SearchingMemoryClient(
            Candidate(0.9, seeded.SecondStepId), Candidate(0.8, seeded.SecondStepId)).Object);

        var context = await manager.PrepareAsync(seeded.UserId, "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Equal(2, Assert.Single(context.ScoringCandidates).Candidates.Count);
        Assert.Equal(seeded.SecondStepId, Assert.Single(context.SourceAnswers).Id);
    }

    [Fact]
    public async Task StepOfAnotherUserIsNotResolvedAndClaimIsNotWritten()
    {
        await using var dbContext = CreateDbContext();
        var foreign = await SeedValidationAsync(dbContext, "Foreign answer.", "Foreign follow-up.");
        var memory = SearchingMemoryClient(Candidate(0.9, foreign.SecondStepId));
        var manager = CreateManager(dbContext, ExtractingScoringClient(), memory.Object);

        var context = await manager.PrepareAsync(Guid.NewGuid(), "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Empty(context.SourceAnswers);
        Assert.Empty(Assert.Single(context.ScoringCandidates).Candidates);
        Assert.Contains(0, context.IncompleteCandidates);
        await manager.ApplyAsync(context, Guid.NewGuid(), Guid.NewGuid(), new Scoring.VSScoreStepResponse { PairJudgments = [] }, CancellationToken.None);
        memory.Verify(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SourceAnswerBudgetKeepsMoreSimilarCandidatesAndSkipsIncompleteWrites()
    {
        await using var dbContext = CreateDbContext();
        var userId = Guid.NewGuid();
        var longAnswer = new string('a', ValidationInputLimits.MaximumUserAnswerCharacters);
        var stepIds = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            stepIds.Add((await SeedValidationAsync(dbContext, longAnswer, longAnswer, userId)).SecondStepId);
        }

        var memory = SearchingMemoryClient(
            Candidate(0.7, stepIds[2]), Candidate(0.9, stepIds[0]), Candidate(0.8, stepIds[1]));
        var manager = CreateManager(dbContext, ExtractingScoringClient(), memory.Object);

        var context = await manager.PrepareAsync(userId, "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Equal([stepIds[0], stepIds[1]], context.SourceAnswers.Select(answer => answer.Id));
        Assert.Equal(2, Assert.Single(context.ScoringCandidates).Candidates.Count);
        Assert.Contains(0, context.IncompleteCandidates);
        await manager.ApplyAsync(context, Guid.NewGuid(), Guid.NewGuid(), new Scoring.VSScoreStepResponse { PairJudgments = [] }, CancellationToken.None);
        memory.Verify(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HighestPriorityJudgmentWinsOverSimilarity()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        Memory.CreateRequest? created = null;
        memory.Setup(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Memory.CreateRequest, CancellationToken>((request, _) => created = request)
            .ReturnsAsync(new Memory.CreateResponse { Ids = [Guid.NewGuid()] });
        var manager = CreateManager(dbContext, Mock.Of<Scoring.IValidationScoringServiceClient>(), memory.Object);
        var same = Candidate(0.9, Guid.NewGuid());
        var contradiction = Candidate(0.5, Guid.NewGuid());
        var context = new ClaimMemoryContext();
        context.Claims.Add(Claim("User lives in Berlin"));
        context.Candidates.Add([same, contradiction]);
        var validationId = Guid.NewGuid();
        var stepId = Guid.NewGuid();

        await manager.ApplyAsync(context, validationId, stepId, new Scoring.VSScoreStepResponse
        {
            PairJudgments =
            [
                new() { NewClaimIndex = 0, CandidateId = same.Id, Verdict = Scoring.VSClaimVerdict.Same },
                new() { NewClaimIndex = 0, CandidateId = contradiction.Id, Verdict = Scoring.VSClaimVerdict.Contradicts }
            ]
        }, CancellationToken.None);

        Assert.NotNull(created);
        var claim = Assert.Single(created.Claims);
        Assert.Equal(stepId, claim.CreatedInStepId);
        Assert.Equal(validationId, claim.CreatedInValidationId);
        memory.Verify(client => client.SeenAsync(It.IsAny<Memory.SeenRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MissingJudgmentDoesNotWriteClaim()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<Memory.IClaimMemoryServiceClient>(MockBehavior.Strict);
        var manager = CreateManager(dbContext, Mock.Of<Scoring.IValidationScoringServiceClient>(), memory.Object);
        var context = new ClaimMemoryContext();
        context.Claims.Add(Claim("User lives in Berlin"));
        context.Candidates.Add([Candidate(0.8, Guid.NewGuid())]);

        await manager.ApplyAsync(context, Guid.NewGuid(), Guid.NewGuid(), new Scoring.VSScoreStepResponse
        {
            PairJudgments = []
        }, CancellationToken.None);

        memory.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OversizedSourceAnswerMarksClaimIncomplete()
    {
        await using var dbContext = CreateDbContext();
        var seeded = await SeedValidationAsync(dbContext, "Initial answer.",
            new string('a', ValidationInputLimits.MaximumUserAnswerCharacters + 1));
        var manager = CreateManager(dbContext, ExtractingScoringClient(), SearchingMemoryClient(Candidate(0.9, seeded.SecondStepId)).Object);

        var context = await manager.PrepareAsync(seeded.UserId, "Question", "Answer", FollowUp(), CancellationToken.None);

        Assert.Empty(context.SourceAnswers);
        Assert.Contains(0, context.IncompleteCandidates);
    }

    [Fact]
    public async Task UnmappableClaimIsSkippedWithoutFailingTheStep()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        Memory.CreateRequest? created = null;
        memory.Setup(client => client.CreateAsync(It.IsAny<Memory.CreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Memory.CreateRequest, CancellationToken>((request, _) => created = request)
            .ReturnsAsync(new Memory.CreateResponse { Ids = [Guid.NewGuid()] });
        var manager = CreateManager(dbContext, Mock.Of<Scoring.IValidationScoringServiceClient>(), memory.Object);
        var context = new ClaimMemoryContext();
        var unmappable = Claim("Unmappable claim");
        unmappable.Category = (Scoring.VSClaimCategory)99;
        context.Claims.Add(unmappable);
        context.Claims.Add(Claim("User lives in Berlin"));
        context.Candidates.Add([]);
        context.Candidates.Add([]);

        await manager.ApplyAsync(context, Guid.NewGuid(), Guid.NewGuid(),
            new Scoring.VSScoreStepResponse { PairJudgments = [] }, CancellationToken.None);

        Assert.Equal("User lives in Berlin", Assert.Single(created!.Claims).Text);
    }

    [Fact]
    public async Task WritesAfterAScoredStepShareOneTimeLimit()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        memory.Setup(client => client.SeenAsync(It.IsAny<Memory.SeenRequest>(), It.IsAny<CancellationToken>()))
            .Returns<Memory.SeenRequest, CancellationToken>((_, token) => Task.Delay(Timeout.Infinite, token));
        var manager = CreateManager(
            dbContext, Mock.Of<Scoring.IValidationScoringServiceClient>(), memory.Object, timeoutSeconds: 1);
        var context = new ClaimMemoryContext();
        var judgments = new List<Scoring.VSClaimJudgmentModel>();
        for (var index = 0; index < 5; index++)
        {
            var candidate = Candidate(0.9, Guid.NewGuid());
            context.Claims.Add(Claim("User lives in Berlin"));
            context.Candidates.Add([candidate]);
            judgments.Add(new() { NewClaimIndex = index, CandidateId = candidate.Id, Verdict = Scoring.VSClaimVerdict.Same });
        }

        var stopwatch = Stopwatch.StartNew();
        await manager.ApplyAsync(context, Guid.NewGuid(), Guid.NewGuid(),
            new Scoring.VSScoreStepResponse { PairJudgments = judgments }, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        // With a limit per write, five writes that never answer would take five seconds.
        Assert.InRange(stopwatch.Elapsed.TotalSeconds, 0.5, 3);
    }

    private static List<Scoring.VSInquiryModel> FollowUp() =>
        [new Scoring.VSInquiryModel { Inquiry = "Inquiry", UserAnswer = "Answer" }];

    private static ClaimMemoryManager CreateManager(
        BusinessDbContext dbContext, Scoring.IValidationScoringServiceClient scoring, Memory.IClaimMemoryServiceClient memory,
        int timeoutSeconds = 35) =>
        new(dbContext, scoring, memory, Options.Create(new ClaimMemorySettings { TimeoutSeconds = timeoutSeconds }), NullLogger<ClaimMemoryManager>.Instance);

    private static Scoring.IValidationScoringServiceClient ExtractingScoringClient()
    {
        var scoring = new Mock<Scoring.IValidationScoringServiceClient>();
        scoring.Setup(client => client.ExtractClaimsAsync(It.IsAny<Scoring.VSExtractClaimsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Scoring.VSExtractClaimsResponse { Claims = [Claim("User lives in Berlin")] });
        return scoring.Object;
    }

    private static Mock<Memory.IClaimMemoryServiceClient> SearchingMemoryClient(params Memory.ClaimCandidateModel[] candidates)
    {
        var memory = new Mock<Memory.IClaimMemoryServiceClient>();
        memory.Setup(client => client.SearchAsync(It.IsAny<Memory.SearchRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Memory.SearchResponse
            {
                Results = [new Memory.SearchResultModel { Candidates = candidates.ToList() }]
            });
        return memory;
    }

    private static async Task<(Guid UserId, Guid FirstStepId, Guid SecondStepId)> SeedValidationAsync(
        BusinessDbContext dbContext, string initialAnswer, string secondAnswer,
        Guid? userId = null, string? firstStepAnswer = null)
    {
        var user = userId is { } existingUserId
            ? await dbContext.Users.SingleOrDefaultAsync(existing => existing.Id == existingUserId)
            : null;
        if (user is null)
        {
            user = new User
            {
                Id = userId ?? Guid.NewGuid(),
                Email = $"{Guid.NewGuid()}@example.com",
                DisplayName = "User"
            };
            dbContext.Users.Add(user);
        }

        var createdAt = DateTime.UtcNow;
        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Question = "Where do you live?",
            InitialAnswer = initialAnswer,
            CreatedAt = createdAt
        };
        var firstStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 1,
            CreatedAt = createdAt,
            Inquiry = validation.Question,
            UserAnswer = firstStepAnswer ?? initialAnswer
        };
        var secondStep = new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 2,
            CreatedAt = createdAt.AddSeconds(1),
            Inquiry = "Since when?",
            UserAnswer = secondAnswer
        };
        validation.Steps.Add(firstStep);
        validation.Steps.Add(secondStep);
        dbContext.Validations.Add(validation);
        await dbContext.SaveChangesAsync();
        return (user.Id, firstStep.Id, secondStep.Id);
    }

    private static BusinessDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<BusinessDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Scoring.VSExtractedClaimModel Claim(string text) => new()
    {
        Category = Scoring.VSClaimCategory.Location,
        Subject = Scoring.VSClaimSubject.Self,
        Text = text
    };

    private static Memory.ClaimCandidateModel Candidate(double similarity, Guid stepId) => new()
    {
        Id = Guid.NewGuid(),
        Category = Memory.ClaimCategory.Location,
        Subject = Memory.ClaimSubject.Self,
        Text = "Previous claim",
        CreatedInStepId = stepId,
        Similarity = similarity
    };
}
