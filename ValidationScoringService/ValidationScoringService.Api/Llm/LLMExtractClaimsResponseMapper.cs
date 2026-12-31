using System.Globalization;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm;

public static class LLMExtractClaimsResponseMapper
{
    public static VSExtractClaimsResponse Map(LLMExtractClaimsResult validatedResult)
    {
        ArgumentNullException.ThrowIfNull(validatedResult);
        ArgumentNullException.ThrowIfNull(validatedResult.Claims);

        return new VSExtractClaimsResponse
        {
            Claims = validatedResult.Claims.Select(claim => new VSExtractedClaimModel
            {
                Category = Enum.Parse<VSClaimCategory>(claim.Category!, true),
                Subject = Enum.Parse<VSClaimSubject>(claim.Subject!, true),
                Text = claim.Text!,
                ValidFrom = ParseDate(claim.ValidFrom),
                ValidTo = ParseDate(claim.ValidTo)
            }).ToList()
        };
    }

    private static DateOnly? ParseDate(string? value) =>
        value is null
            ? null
            : DateOnly.ParseExact(value, LLMExtractClaimsResultValidator.DateFormat, CultureInfo.InvariantCulture);
}
