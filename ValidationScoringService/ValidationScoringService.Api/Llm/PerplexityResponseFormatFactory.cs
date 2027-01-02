
using System.Text.Json;
using ValidationScoringService.Api.Contracts;

namespace ValidationScoringService.Api.Llm;

public static class PerplexityResponseFormatFactory
{
    public static PerplexityResponseFormat CreateValidationResult(bool includeClaimJudgments = false)
    {
        var properties = new Dictionary<string, object>
        {
            ["score"] = new { type = "number", minimum = 0.0, maximum = 1.0 },
            ["explanation"] = new { type = "string", maxLength = ValidationInputLimits.MaximumExplanationCharacters },
            ["isFinal"] = new { type = "boolean" },
            ["nextInquiry"] = new
            {
                anyOf = new object[]
                {
                    new { type = "string", maxLength = ValidationInputLimits.MaximumInquiryCharacters },
                    new { type = "null" }
                }
            }
        };
        var required = new List<string> { "score", "explanation", "isFinal", "nextInquiry" };
        if (includeClaimJudgments)
        {
            properties["pairJudgments"] = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        newClaimIndex = new { type = "integer", minimum = 0 },
                        candidateId = new { type = "string", format = "uuid" },
                        verdict = new { type = "string", @enum = new[] { "same", "consistent", "contradicts", "updated", "unrelated" } }
                    },
                    required = new[] { "newClaimIndex", "candidateId", "verdict" },
                    additionalProperties = false
                }
            };
            required.Add("pairJudgments");
        }

        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties,
            required,
            additionalProperties = false
        });

        return new PerplexityResponseFormat
        {
            JsonSchema = new PerplexityJsonSchema
            {
                SchemaIdentifier = "ValidationResult",
                Schema = schema
            }
        };
    }

    public static PerplexityResponseFormat CreateClaimExtractionResult()
    {
        var dateSchema = new
        {
            anyOf = new object[] { new { type = "string", format = "date" }, new { type = "null" } }
        };
        var schema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                claims = new
                {
                    type = "array",
                    maxItems = ValidationInputLimits.MaximumClaims,
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            category = new { type = "string", @enum = Enum.GetNames<VSClaimCategory>() },
                            subject = new { type = "string", @enum = Enum.GetNames<VSClaimSubject>() },
                            text = new { type = "string", maxLength = ValidationInputLimits.MaximumClaimTextCharacters },
                            validFrom = dateSchema,
                            validTo = dateSchema
                        },
                        required = new[] { "category", "subject", "text", "validFrom", "validTo" },
                        additionalProperties = false
                    }
                }
            },
            required = new[] { "claims" },
            additionalProperties = false
        });
        return new PerplexityResponseFormat
        {
            JsonSchema = new PerplexityJsonSchema { SchemaIdentifier = "ClaimExtraction", Schema = schema }
        };
    }
}
