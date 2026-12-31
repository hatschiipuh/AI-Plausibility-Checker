using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMExtractClaimsResultValidatorTests
{
    [Fact]
    public void Validate_WithValidClaim_ReturnsClaim()
    {
        var claim = CreateClaim();

        var result = LLMExtractClaimsResultValidator.Validate(Wrap(claim));

        Assert.Same(claim, Assert.Single(result.Claims!));
    }

    [Fact]
    public void Validate_WithEmptyClaimList_ReturnsEmptyList()
    {
        var result = LLMExtractClaimsResultValidator.Validate(new LLMExtractClaimsResult { Claims = [] });

        Assert.Empty(result.Claims!);
    }

    [Fact]
    public void Validate_WithMissingResult_Throws()
    {
        Assert.Throws<LLMResponseException>(() => LLMExtractClaimsResultValidator.Validate(null));
    }

    [Fact]
    public void Validate_WithMissingClaimList_Throws()
    {
        Assert.Throws<LLMResponseException>(() =>
            LLMExtractClaimsResultValidator.Validate(new LLMExtractClaimsResult()));
    }

    [Fact]
    public void Validate_WithNullClaim_DiscardsClaim()
    {
        var result = LLMExtractClaimsResultValidator.Validate(
            new LLMExtractClaimsResult { Claims = [null!, CreateClaim()] });

        Assert.Single(result.Claims!);
    }

    public static TheoryData<LLMExtractedClaim> InvalidClaims => new()
    {
        CreateClaim(category: "Other"),
        CreateClaim(category: null),
        CreateClaim(subject: "Someone"),
        CreateClaim(subject: null),
        CreateClaim(text: " "),
        CreateClaim(text: new string('a', ValidationInputLimits.MaximumClaimTextCharacters + 1)),
        CreateClaim(validFrom: "2019-13-01"),
        CreateClaim(validFrom: "01.01.2019"),
        CreateClaim(validTo: "2019"),
        CreateClaim(validFrom: "2020-01-01", validTo: "2019-12-31")
    };

    [Theory]
    [MemberData(nameof(InvalidClaims))]
    public void Validate_WithInvalidClaim_DiscardsClaim(LLMExtractedClaim claim)
    {
        var result = LLMExtractClaimsResultValidator.Validate(Wrap(claim));

        Assert.Empty(result.Claims!);
    }

    [Fact]
    public void Validate_WithCaseInsensitiveEnumNames_ReturnsClaim()
    {
        var result = LLMExtractClaimsResultValidator.Validate(
            Wrap(CreateClaim(category: "location", subject: "SELF")));

        Assert.Single(result.Claims!);
    }

    [Fact]
    public void Validate_WithSameStartAndEnd_ReturnsClaim()
    {
        var result = LLMExtractClaimsResultValidator.Validate(
            Wrap(CreateClaim(validFrom: "2019-01-01", validTo: "2019-01-01")));

        Assert.Single(result.Claims!);
    }

    [Fact]
    public void Validate_WithTooManyClaims_KeepsFirstClaimsUpToLimit()
    {
        var claims = Enumerable.Range(0, ValidationInputLimits.MaximumClaims + 2)
            .Select(index => CreateClaim(text: $"Claim {index}"))
            .ToList();

        var result = LLMExtractClaimsResultValidator.Validate(new LLMExtractClaimsResult { Claims = claims });

        Assert.Equal(claims.Take(ValidationInputLimits.MaximumClaims), result.Claims!);
    }

    [Fact]
    public void Validate_WithInvalidClaimsBeforeLimit_DoesNotCountThem()
    {
        var claims = new List<LLMExtractedClaim> { CreateClaim(category: "Other") };
        claims.AddRange(Enumerable.Range(0, ValidationInputLimits.MaximumClaims)
            .Select(index => CreateClaim(text: $"Claim {index}")));

        var result = LLMExtractClaimsResultValidator.Validate(new LLMExtractClaimsResult { Claims = claims });

        Assert.Equal(ValidationInputLimits.MaximumClaims, result.Claims!.Count);
        Assert.DoesNotContain(claims[0], result.Claims);
    }

    private static LLMExtractClaimsResult Wrap(LLMExtractedClaim claim) => new() { Claims = [claim] };

    private static LLMExtractedClaim CreateClaim(
        string? category = "Location",
        string? subject = "Self",
        string? text = "User lives in Berlin since 2019",
        string? validFrom = "2019-01-01",
        string? validTo = null) => new()
        {
            Category = category,
            Subject = subject,
            Text = text,
            ValidFrom = validFrom,
            ValidTo = validTo
        };
}
