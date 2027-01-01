namespace ValidationScoringService.Api.Tests.Integration;

// A request that the service under test sent to the LLM provider.
public sealed record RecordedRequest(HttpMethod Method, string Path, string Body, string? Authorization);
