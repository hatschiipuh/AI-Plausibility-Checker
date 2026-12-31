namespace BusinessService.Api.Contracts;

public sealed class AuthResponse
{
    public string AccessToken { get; set; } = string.Empty;
    public UserModel User { get; set; } = new();
}