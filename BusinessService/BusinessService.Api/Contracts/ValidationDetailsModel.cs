namespace BusinessService.Api.Contracts;

public sealed class ValidationDetailsModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Question { get; set; } = string.Empty;
    public string InitialAnswer { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<ValidationStepModel> Steps { get; set; } = new();
}