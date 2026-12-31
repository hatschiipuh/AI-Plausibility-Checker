using System.Globalization;
using ValidationScoringService.Api.Contracts;
using ValidationScoringService.Api.Llm.Model;

namespace ValidationScoringService.Api.Llm;

public static class LLMExtractClaimsResultValidator
{
    public const string DateFormat = "yyyy-MM-dd";

    public static LLMExtractClaimsResult Validate(LLMExtractClaimsResult? result)
    {
        if (result?.Claims is null)
        {
            throw new LLMResponseException("The claim extraction response contains no claim list.");
        }

        return new LLMExtractClaimsResult
        {
            Claims = result.Claims
                .Where(IsValid)
                .Take(ValidationInputLimits.MaximumClaims)
                .ToList()
        };
    }

    private static bool IsValid(LLMExtractedClaim? claim) =>
        claim is not null
        && IsDefinedName<VSClaimCategory>(claim.Category)
        && IsDefinedName<VSClaimSubject>(claim.Subject)
        && !string.IsNullOrWhiteSpace(claim.Text)
        && claim.Text.Length <= ValidationInputLimits.MaximumClaimTextCharacters
        && TryParseDate(claim.ValidFrom, out var validFrom)
        && TryParseDate(claim.ValidTo, out var validTo)
        && (validFrom is null || validTo is null || validTo >= validFrom);

    private static bool IsDefinedName<T>(string? value) where T : struct, Enum =>
        value is not null && Enum.GetNames<T>().Contains(value, StringComparer.OrdinalIgnoreCase);

    private static bool TryParseDate(string? value, out DateOnly? date)
    {
        date = null;
        if (value is null)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }
}
