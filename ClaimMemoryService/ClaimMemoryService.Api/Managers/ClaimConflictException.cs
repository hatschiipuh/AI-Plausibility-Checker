namespace ClaimMemoryService.Api.Managers;

// The request is valid, but the current state of a claim prevents it. Mapped to 409 Conflict.
public sealed class ClaimConflictException(string message) : Exception(message);
