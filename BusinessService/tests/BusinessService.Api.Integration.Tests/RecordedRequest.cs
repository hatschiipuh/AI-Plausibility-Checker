namespace BusinessService.Api.Integration.Tests;

// A request that the service under test sent to a downstream service.
public sealed record RecordedRequest(
    HttpMethod Method, string Path, string Body, string? Authorization, string? ApiKey);
