namespace BusinessService.Api.Contracts;

public static class AuthInputLimits
{
    // Longest address that a mail server accepts.
    public const int MaximumEmailCharacters = 254;
    public const int MaximumDisplayNameCharacters = 100;
    public const int MinimumPasswordCharacters = 8;

    // Hashing is deliberately slow, so the input to it is bounded.
    public const int MaximumPasswordCharacters = 128;
}
