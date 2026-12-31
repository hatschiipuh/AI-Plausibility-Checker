namespace ClaimMemoryService.Api.Contracts;

public sealed class CreateRequest
{
    public List<ClaimModel> Claims { get; set; } = [];
}
