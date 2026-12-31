namespace ValidationScoringService.Api.Llm.Model;

public sealed class LLMExtractedClaim
{
    public string? Category { get; set; }
    public string? Subject { get; set; }
    public string? Text { get; set; }
    public string? ValidFrom { get; set; }
    public string? ValidTo { get; set; }
}
