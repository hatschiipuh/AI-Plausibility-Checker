using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Managers;
using ClaimMemoryService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimMemoryService.Api.Tests;

public sealed class ClaimMemoryManagerTests
{
    [Fact]
    public async Task TimestampsReadFromTheDatabaseAreUtc()
    {
        await using var store = await TestStore.CreateAsync();
        var before = DateTime.UtcNow;
        await store.Manager.CreateAsync(
            Guid.NewGuid(), new CreateRequest { Claims = [ClaimWithText("stored")] }, CancellationToken.None);

        // SQLite drops the kind of a DateTime. Without the converter the value would be "unspecified".
        store.Db.ChangeTracker.Clear();
        var claim = await store.Db.Claims.SingleAsync();

        Assert.Equal(DateTimeKind.Utc, claim.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, claim.LastConfirmedAt.Kind);
        Assert.InRange(claim.CreatedAt, before, DateTime.UtcNow);
    }

    [Fact]
    public async Task EmptySearchDoesNotCallEmbeddingClient()
    {
        await using var store = await TestStore.CreateAsync();
        var response = await store.Manager.SearchAsync(Guid.NewGuid(), new SearchRequest(), CancellationToken.None);
        Assert.Empty(response.Results);
        Assert.Equal(0, store.Embeddings.Calls);
    }

    [Fact]
    public async Task SearchReturnsOnlyValidActiveUserClaimsWithoutSimilarityThreshold()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var right = ClaimWithText("right");
        var created = await store.Manager.CreateAsync(user, new CreateRequest
        {
            Claims = [right, ClaimWithText("opposite"), ClaimWithText("orthogonal"), ClaimWithText("corrupt"), ClaimWithText("other-model")]
        }, CancellationToken.None);
        await store.Manager.CreateAsync(Guid.NewGuid(), new CreateRequest { Claims = [ClaimWithText("other-user")] }, CancellationToken.None);
        var claims = await store.Db.Claims.Where(claim => claim.UserId == user).ToListAsync();
        claims.Single(claim => claim.Id == created.Ids[2]).Status = ClaimStatus.Refuted;
        claims.Single(claim => claim.Id == created.Ids[3]).Embedding = [1];
        claims.Single(claim => claim.Id == created.Ids[4]).EmbeddingModel = "old";
        await store.Db.SaveChangesAsync();

        var response = await store.Manager.SearchAsync(
            user, new SearchRequest { Texts = ["right"] }, CancellationToken.None);

        var candidates = Assert.Single(response.Results).Candidates;
        Assert.Equal(2, candidates.Count);
        Assert.Equal("right", candidates[0].Text);
        Assert.Equal(right.CreatedInStepId, candidates[0].CreatedInStepId);
        Assert.Equal("opposite", candidates[1].Text);
        Assert.Equal(-1, candidates[1].Similarity, 5);
    }

    [Fact]
    public async Task StoresOneByteForEachDimensionOfAnEmbedding()
    {
        await using var store = await TestStore.CreateAsync();

        await store.Manager.CreateAsync(
            Guid.NewGuid(), new CreateRequest { Claims = [ClaimWithText("opposite")] }, CancellationToken.None);

        // The vector (-1, 0) as int8: two bytes, not the eight bytes of two float values.
        Assert.Equal(new byte[] { 255, 0 }, (await store.Db.Claims.SingleAsync()).Embedding);
    }

    [Fact]
    public async Task SearchSkipsAnEmbeddingInTheFormerFloatFormat()
    {
        var logger = new ListLogger<ClaimMemoryManager>();
        await using var store = await TestStore.CreateAsync(logger);
        var user = Guid.NewGuid();
        var id = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("right")] }, CancellationToken.None)).Ids);
        var claim = await store.Db.Claims.SingleAsync();
        claim.Embedding = [.. BitConverter.GetBytes(1f), .. BitConverter.GetBytes(0f)];
        await store.Db.SaveChangesAsync();

        var response = await store.Manager.SearchAsync(
            user, new SearchRequest { Texts = ["right"] }, CancellationToken.None);

        Assert.Empty(Assert.Single(response.Results).Candidates);
        Assert.Equal($"Skipping claim {id} with an invalid embedding.", Assert.Single(logger.Messages));
    }

    [Fact]
    public async Task DeleteAllForUserRemovesTheClaimsOfThatUserWithoutLoadingThem()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("first"), ClaimWithText("second")] }, CancellationToken.None);
        var otherId = Assert.Single((await store.Manager.CreateAsync(
            other, new CreateRequest { Claims = [ClaimWithText("other")] }, CancellationToken.None)).Ids);
        store.Db.ChangeTracker.Clear();

        await store.Manager.DeleteAllForUserAsync(user, CancellationToken.None);

        Assert.Empty(store.Db.ChangeTracker.Entries());
        Assert.Equal(otherId, (await store.Db.Claims.AsNoTracking().SingleAsync()).Id);
    }

    [Fact]
    public async Task ClaimsCannotBeChangedOrDeletedByAnotherUser()
    {
        await using var store = await TestStore.CreateAsync();
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var id = Assert.Single((await store.Manager.CreateAsync(
            owner, new CreateRequest { Claims = [ClaimWithText("right")] }, CancellationToken.None)).Ids);

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            store.Manager.SeenAsync(other, new SeenRequest { Id = id }, CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            store.Manager.SupersedeAsync(other, new SupersedeRequest { ExistingClaimId = id, Claim = ClaimWithText("updated") }, CancellationToken.None));
        await store.Manager.DeleteAllForUserAsync(other, CancellationToken.None);
        Assert.True(await store.Db.Claims.AnyAsync(claim => claim.Id == id));
    }

    [Fact]
    public async Task FailedEmbeddingLeavesPreviousClaimUnchanged()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var id = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("right")] }, CancellationToken.None)).Ids);
        store.Embeddings.Fail = true;

        await Assert.ThrowsAsync<HttpRequestException>(() => store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = id, Claim = ClaimWithText("updated") }, CancellationToken.None));

        var claim = await store.Db.Claims.SingleAsync();
        Assert.Equal(ClaimStatus.Active, claim.Status);
        Assert.Null(claim.ValidTo);
    }

    [Fact]
    public async Task SupersedeWithoutDateMarksPreviousClaimSuperseded()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var id = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("old")] }, CancellationToken.None)).Ids);

        var response = await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = id, Claim = ClaimWithText("new") }, CancellationToken.None);

        var old = await store.Db.Claims.SingleAsync(claim => claim.Id == id);
        var current = await store.Db.Claims.SingleAsync(claim => claim.Id == response.Id);
        Assert.Equal(ClaimStatus.Superseded, old.Status);
        Assert.Null(old.ValidTo);
        Assert.Equal(ClaimStatus.Active, current.Status);
        var search = await store.Manager.SearchAsync(
            user, new SearchRequest { Texts = ["new"] }, CancellationToken.None);
        Assert.Equal(response.Id, Assert.Single(Assert.Single(search.Results).Candidates).Id);
    }

    [Fact]
    public async Task SupersedeWithAnEarlierStartStoresAClaimOfItsOwn()
    {
        var logger = new ListLogger<ClaimMemoryManager>();
        await using var store = await TestStore.CreateAsync(logger);
        var user = Guid.NewGuid();
        var existing = ClaimWithText("existing");
        existing.ValidFrom = new DateOnly(2020, 1, 1);
        var existingId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [existing] }, CancellationToken.None)).Ids);
        var earlier = ClaimWithText("earlier");
        earlier.ValidFrom = new DateOnly(2015, 1, 1);

        var response = await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = existingId, Claim = earlier }, CancellationToken.None);

        store.Db.ChangeTracker.Clear();
        var claims = await store.Db.Claims.AsNoTracking().ToListAsync();
        var stored = claims.Single(claim => claim.Id == response.Id);
        var untouched = claims.Single(claim => claim.Id == existingId);
        Assert.Equal(ClaimStatus.Active, stored.Status);
        Assert.Equal(new DateOnly(2015, 1, 1), stored.ValidFrom);
        Assert.Null(stored.SupersedesClaimId);
        Assert.Null(stored.PreviousValidTo);
        Assert.Equal(ClaimStatus.Active, untouched.Status);
        Assert.Null(untouched.ValidTo);
        Assert.Equal(
            $"Storing claim {response.Id} without superseding claim {existingId}: StartsBeforeExistingClaim.",
            Assert.Single(logger.Messages));
    }

    [Fact]
    public async Task RefutingAClaimOfItsOwnLeavesTheExistingClaimUnchanged()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var refutedValidation = Guid.NewGuid();
        var existing = ClaimWithText("existing");
        existing.ValidFrom = new DateOnly(2020, 1, 1);
        existing.ValidTo = new DateOnly(2024, 12, 31);
        var existingId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [existing] }, CancellationToken.None)).Ids);
        var earlier = ClaimWithText("earlier");
        earlier.ValidFrom = new DateOnly(2015, 1, 1);
        earlier.CreatedInValidationId = refutedValidation;
        var earlierId = (await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = existingId, Claim = earlier }, CancellationToken.None)).Id;

        await store.Manager.RefuteByValidationAsync(user, refutedValidation, CancellationToken.None);

        store.Db.ChangeTracker.Clear();
        var claims = await store.Db.Claims.AsNoTracking().ToListAsync();
        Assert.Equal(ClaimStatus.Refuted, claims.Single(claim => claim.Id == earlierId).Status);
        Assert.Equal(ClaimStatus.Active, claims.Single(claim => claim.Id == existingId).Status);
        Assert.Equal(new DateOnly(2024, 12, 31), claims.Single(claim => claim.Id == existingId).ValidTo);
    }

    [Fact]
    public async Task SupersedeWithALaterStartEndsTheExistingClaimAndRefuteRestoresIt()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var refutedValidation = Guid.NewGuid();
        var existing = ClaimWithText("existing");
        existing.ValidFrom = new DateOnly(2020, 1, 1);
        var existingId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [existing] }, CancellationToken.None)).Ids);
        var later = ClaimWithText("later");
        later.ValidFrom = new DateOnly(2023, 1, 1);
        later.CreatedInValidationId = refutedValidation;

        await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = existingId, Claim = later }, CancellationToken.None);
        var ended = (await store.Db.Claims.AsNoTracking().SingleAsync(claim => claim.Id == existingId)).ValidTo;
        await store.Manager.RefuteByValidationAsync(user, refutedValidation, CancellationToken.None);

        store.Db.ChangeTracker.Clear();
        var restored = await store.Db.Claims.AsNoTracking().SingleAsync(claim => claim.Id == existingId);
        Assert.Equal(new DateOnly(2022, 12, 31), ended);
        Assert.Equal(ClaimStatus.Active, restored.Status);
        Assert.Null(restored.ValidTo);
    }

    [Fact]
    public async Task SupersedeRejectsTheEarliestPossibleStartDate()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var existingId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("existing")] }, CancellationToken.None)).Ids);
        var calls = store.Embeddings.Calls;
        var claim = ClaimWithText("new");
        claim.ValidFrom = DateOnly.MinValue;

        await Assert.ThrowsAsync<ArgumentException>(() => store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = existingId, Claim = claim }, CancellationToken.None));

        Assert.Equal(calls, store.Embeddings.Calls);
        Assert.Equal(1, await store.Db.Claims.CountAsync());
    }

    [Fact]
    public async Task RefutingMiddleSupersedeCorrectsUnambiguousHistoryAndIsIdempotent()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var middleValidation = Guid.NewGuid();
        var first = ClaimWithText("first");
        first.ValidFrom = new DateOnly(2020, 1, 1);
        var firstId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [first] }, CancellationToken.None)).Ids);
        var middle = ClaimWithText("middle");
        middle.ValidFrom = new DateOnly(2021, 1, 1);
        middle.CreatedInValidationId = middleValidation;
        var middleId = (await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = firstId, Claim = middle }, CancellationToken.None)).Id;
        var last = ClaimWithText("last");
        last.ValidFrom = new DateOnly(2022, 1, 1);
        last.CreatedInValidationId = Guid.NewGuid();
        var lastId = (await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = middleId, Claim = last }, CancellationToken.None)).Id;

        await store.Manager.RefuteByValidationAsync(user, middleValidation, CancellationToken.None);
        await store.Manager.RefuteByValidationAsync(user, middleValidation, CancellationToken.None);

        var claims = await store.Db.Claims.ToListAsync();
        Assert.Equal(new DateOnly(2021, 12, 31), claims.Single(claim => claim.Id == firstId).ValidTo);
        Assert.Equal(ClaimStatus.Refuted, claims.Single(claim => claim.Id == middleId).Status);
        Assert.Equal(firstId, claims.Single(claim => claim.Id == lastId).SupersedesClaimId);
        Assert.Equal(ClaimStatus.Active, claims.Single(claim => claim.Id == lastId).Status);
    }

    [Fact]
    public async Task RefuteLoadsOnlyTheValidationAndItsHistory()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var refutedValidation = Guid.NewGuid();
        var unrelated = ClaimWithText("unrelated");
        unrelated.CreatedInValidationId = Guid.NewGuid();
        var unrelatedId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [unrelated] }, CancellationToken.None)).Ids);
        var previousId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("previous")] }, CancellationToken.None)).Ids);
        var successor = ClaimWithText("successor");
        successor.CreatedInValidationId = refutedValidation;
        var successorId = (await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = previousId, Claim = successor }, CancellationToken.None)).Id;
        store.Db.ChangeTracker.Clear();

        await store.Manager.RefuteByValidationAsync(user, refutedValidation, CancellationToken.None);

        var tracked = store.Db.ChangeTracker.Entries<Claim>().Select(entry => entry.Entity.Id).ToList();
        Assert.DoesNotContain(unrelatedId, tracked);
        Assert.Contains(previousId, tracked);
        Assert.Contains(successorId, tracked);
        store.Db.ChangeTracker.Clear();
        var claims = await store.Db.Claims.AsNoTracking().ToListAsync();
        Assert.Equal(ClaimStatus.Active, claims.Single(claim => claim.Id == previousId).Status);
        Assert.Equal(ClaimStatus.Refuted, claims.Single(claim => claim.Id == successorId).Status);
        Assert.Equal(ClaimStatus.Active, claims.Single(claim => claim.Id == unrelatedId).Status);
    }

    [Fact]
    public async Task SupersedingAnInactiveClaimIsAConflict()
    {
        await using var store = await TestStore.CreateAsync();
        var user = Guid.NewGuid();
        var id = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [ClaimWithText("old")] }, CancellationToken.None)).Ids);
        await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = id, Claim = ClaimWithText("first") }, CancellationToken.None);
        var calls = store.Embeddings.Calls;

        await Assert.ThrowsAsync<ClaimConflictException>(() => store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = id, Claim = ClaimWithText("second") }, CancellationToken.None));

        Assert.Equal(calls, store.Embeddings.Calls);
        Assert.Equal(2, await store.Db.Claims.CountAsync(claim => claim.UserId == user));
    }

    [Fact]
    public async Task RefuteLogsWhyASupersededClaimCannotBeRestored()
    {
        var logger = new ListLogger<ClaimMemoryManager>();
        await using var store = await TestStore.CreateAsync(logger);
        var user = Guid.NewGuid();
        var refutedValidation = Guid.NewGuid();
        var previous = ClaimWithText("previous");
        previous.ValidFrom = new DateOnly(2020, 1, 1);
        var previousId = Assert.Single((await store.Manager.CreateAsync(
            user, new CreateRequest { Claims = [previous] }, CancellationToken.None)).Ids);
        var first = ClaimWithText("first");
        first.ValidFrom = new DateOnly(2021, 1, 1);
        first.CreatedInValidationId = refutedValidation;
        await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = previousId, Claim = first }, CancellationToken.None);
        var sibling = ClaimWithText("sibling");
        sibling.ValidFrom = new DateOnly(2022, 1, 1);
        sibling.CreatedInValidationId = Guid.NewGuid();
        await store.Manager.SupersedeAsync(
            user, new SupersedeRequest { ExistingClaimId = previousId, Claim = sibling }, CancellationToken.None);

        await store.Manager.RefuteByValidationAsync(user, refutedValidation, CancellationToken.None);

        var message = Assert.Single(logger.Messages, entry => entry.StartsWith("Cannot restore superseded claim"));
        Assert.Contains(previousId.ToString(), message);
        Assert.EndsWith(": PreviousSupersededBySibling.", message);
    }

    [Fact]
    public async Task InvalidClaimDoesNotCallEmbeddings()
    {
        await using var store = await TestStore.CreateAsync();
        var input = ClaimWithText(new string('x', 501));
        await Assert.ThrowsAsync<ArgumentException>(() => store.Manager.CreateAsync(
            Guid.NewGuid(), new CreateRequest { Claims = [input] }, CancellationToken.None));
        Assert.Equal(0, store.Embeddings.Calls);
    }

    [Fact]
    public async Task CreateStoresStepReferenceAndRejectsMissingStep()
    {
        await using var store = await TestStore.CreateAsync();
        var input = ClaimWithText("right");

        var id = Assert.Single((await store.Manager.CreateAsync(
            Guid.NewGuid(), new CreateRequest { Claims = [input] }, CancellationToken.None)).Ids);

        Assert.Equal(input.CreatedInStepId, (await store.Db.Claims.SingleAsync(claim => claim.Id == id)).CreatedInStepId);
        var missingStep = ClaimWithText("missing");
        missingStep.CreatedInStepId = Guid.Empty;
        await Assert.ThrowsAsync<ArgumentException>(() => store.Manager.CreateAsync(
            Guid.NewGuid(), new CreateRequest { Claims = [missingStep] }, CancellationToken.None));
        Assert.Equal(1, store.Embeddings.Calls);
    }

    private static ClaimModel ClaimWithText(string text) => new()
    {
        Category = ClaimCategory.Location,
        Subject = ClaimSubject.Self,
        Text = text,
        CreatedInStepId = Guid.NewGuid()
    };
}
