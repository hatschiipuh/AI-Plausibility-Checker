using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace ValidationScoringService.Api.Security;

// Explicit exception to the Controller/Manager naming rule: ASP.NET Core requires an
// AuthenticationHandler<T> for a custom authentication scheme.
public sealed class ServiceApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IOptions<ServiceAuthSettings> serviceAuthSettings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "ServiceApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var suppliedKey))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (suppliedKey.Count != 1 || !IsValidKey(suppliedKey.ToString()))
        {
            return Task.FromResult(AuthenticateResult.Fail("The service API key is invalid."));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }

    // Comparing hashes of equal length keeps the comparison time independent of the supplied key.
    private bool IsValidKey(string suppliedKey) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(suppliedKey)),
            SHA256.HashData(Encoding.UTF8.GetBytes(serviceAuthSettings.Value.ApiKey)));
}
