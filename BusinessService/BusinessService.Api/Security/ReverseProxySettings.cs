namespace BusinessService.Api.Security;

public sealed class ReverseProxySettings
{
    // Enable only when every request reaches the service through a reverse proxy that sets
    // X-Forwarded-For, as in the Compose stack. A client that reaches the service directly could
    // otherwise choose its own address.
    public bool TrustForwardedHeaders { get; init; }
}
