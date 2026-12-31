namespace ValidationScoringService.Api.Contracts;

public sealed class VSSourceAnswerModel
{
    public Guid Id { get; set; }
    public string Inquiry { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
}
