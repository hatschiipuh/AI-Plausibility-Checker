using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Tests.Llm;

public sealed class LLMExtractClaimsResponseMapperTests
{
    [Fact]
    public void Map_WithValidatedResult_MapsAllFields()
    {
        var result = new LLMExtractClaimsResult
        {
            Claims =
            [
                new()
                {
                    Category = "location",
                    Subject = "Other",
                    Text = "The user's sister lives in Berlin",
                    ValidFrom = "2019-01-01",
                    ValidTo = "2020-12-31"
                },
                new() { Category = "Event", Subject = "Self", Text = "User moved" }
            ]
        };

        var response = LLMExtractClaimsResponseMapper.Map(result);

        Assert.Equal(2, response.Claims.Count);
        var first = response.Claims[0];
        Assert.Equal(VSClaimCategory.Location, first.Category);
        Assert.Equal(VSClaimSubject.Other, first.Subject);
        Assert.Equal("The user's sister lives in Berlin", first.Text);
        Assert.Equal(new DateOnly(2019, 1, 1), first.ValidFrom);
        Assert.Equal(new DateOnly(2020, 12, 31), first.ValidTo);
        Assert.Null(response.Claims[1].ValidFrom);
        Assert.Null(response.Claims[1].ValidTo);
    }

    [Fact]
    public void Map_WithEmptyClaimList_ReturnsEmptyResponse()
    {
        var response = LLMExtractClaimsResponseMapper.Map(new LLMExtractClaimsResult { Claims = [] });

        Assert.Empty(response.Claims);
    }

    [Fact]
    public void Map_WithMissingClaimList_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => LLMExtractClaimsResponseMapper.Map(new LLMExtractClaimsResult()));
    }
}
