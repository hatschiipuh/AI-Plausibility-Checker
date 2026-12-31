namespace BusinessService.Api.Managers;

// The request is valid, but the current state prevents it. Mapped to 409 Conflict.
public sealed class ConflictException(string message) : Exception(message);
