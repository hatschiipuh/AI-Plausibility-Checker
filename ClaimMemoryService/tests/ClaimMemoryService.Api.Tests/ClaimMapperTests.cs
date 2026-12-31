using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Mappers;
using ClaimMemoryService.Domain;

namespace ClaimMemoryService.Api.Tests;

public sealed class ClaimMapperTests
{
    [Fact]
    public void ToClaimCopiesModelFieldsAndLeavesManagedFieldsUnset()
    {
        var model = new ClaimModel
        {
            Category = ClaimCategory.Location,
            Subject = ClaimSubject.Self,
            Text = "The user lives in Berlin.",
            ValidFrom = new DateOnly(2019, 1, 1),
            ValidTo = new DateOnly(2024, 12, 31),
            CreatedInValidationId = Guid.NewGuid(),
            CreatedInStepId = Guid.NewGuid()
        };

        var claim = ClaimMapper.ToClaim(model);

        Assert.Equal(model.Category, claim.Category);
        Assert.Equal(model.Subject, claim.Subject);
        Assert.Equal(model.Text, claim.Text);
        Assert.Equal(model.ValidFrom, claim.ValidFrom);
        Assert.Equal(model.ValidTo, claim.ValidTo);
        Assert.Equal(model.CreatedInValidationId, claim.CreatedInValidationId);
        Assert.Equal(model.CreatedInStepId, claim.CreatedInStepId);
        Assert.Equal(Guid.Empty, claim.Id);
        Assert.Equal(Guid.Empty, claim.UserId);
        Assert.Empty(claim.Embedding);
        Assert.Null(claim.SupersedesClaimId);
    }

    [Fact]
    public void ToCandidateCopiesPublicFieldsAndSimilarity()
    {
        var claim = new Claim
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Category = ClaimCategory.Occupation,
            Subject = ClaimSubject.Self,
            Text = "The user works at Elektro Schmidt.",
            ValidFrom = new DateOnly(2020, 5, 1),
            CreatedInStepId = Guid.NewGuid(),
            LastConfirmedAt = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc),
            Embedding = [1, 2, 3, 4]
        };

        var candidate = ClaimMapper.ToCandidate(claim, 0.75);

        Assert.Equal(claim.Id, candidate.Id);
        Assert.Equal(claim.Category, candidate.Category);
        Assert.Equal(claim.Subject, candidate.Subject);
        Assert.Equal(claim.Text, candidate.Text);
        Assert.Equal(claim.ValidFrom, candidate.ValidFrom);
        Assert.Null(candidate.ValidTo);
        Assert.Equal(claim.CreatedInStepId, candidate.CreatedInStepId);
        Assert.Equal(claim.LastConfirmedAt, candidate.LastConfirmedAt);
        Assert.Equal(0.75, candidate.Similarity);
    }
}
