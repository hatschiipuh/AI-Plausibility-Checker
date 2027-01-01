using System.Reflection;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ValidationScoringService.Api.Controllers;
using ValidationScoringService.Api.Security;

namespace ValidationScoringService.Api.Tests.Security;

public sealed class ServiceApiKeyAuthenticationHandlerTests
{
    private const string ServiceKey = "test-service-key";

    [Fact]
    public async Task MissingKeyReturnsNoResult()
    {
        var result = await AuthenticateAsync();
        Assert.True(result.None);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    [InlineData("test-service-key ")]
    [InlineData("TEST-SERVICE-KEY")]
    public async Task WrongKeyFails(string suppliedKey)
    {
        var result = await AuthenticateAsync(suppliedKey);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task MultipleKeysFail()
    {
        var result = await AuthenticateAsync(ServiceKey, ServiceKey);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task CorrectKeySucceeds()
    {
        var result = await AuthenticateAsync(ServiceKey);
        Assert.True(result.Succeeded);
        Assert.True(result.Principal!.Identity!.IsAuthenticated);
        Assert.Equal(ServiceApiKeyAuthenticationHandler.SchemeName, result.Ticket!.AuthenticationScheme);
    }

    [Fact]
    public void EveryControllerRequiresAuthorization()
    {
        var controllers = typeof(ValidationScoringController).Assembly.GetTypes()
            .Where(type => type.Name.EndsWith("Controller", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(controllers);
        Assert.All(controllers, controller => Assert.Single(controller.GetCustomAttributes<AuthorizeAttribute>()));
        Assert.Empty(typeof(ValidationScoringController).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods().Cast<MemberInfo>().Append(type))
            .SelectMany(member => member.GetCustomAttributes<AllowAnonymousAttribute>()));
    }

    private static async Task<AuthenticateResult> AuthenticateAsync(params string[] keys)
    {
        var options = new Mock<IOptionsMonitor<AuthenticationSchemeOptions>>();
        options.Setup(monitor => monitor.Get(It.IsAny<string>())).Returns(new AuthenticationSchemeOptions());
        var handler = new ServiceApiKeyAuthenticationHandler(
            options.Object, NullLoggerFactory.Instance, UrlEncoder.Default,
            Options.Create(new ServiceAuthSettings { ApiKey = ServiceKey }));
        var context = new DefaultHttpContext();
        if (keys.Length > 0)
        {
            context.Request.Headers[ServiceApiKeyAuthenticationHandler.HeaderName] = keys;
        }

        await handler.InitializeAsync(
            new AuthenticationScheme(
                ServiceApiKeyAuthenticationHandler.SchemeName, null, typeof(ServiceApiKeyAuthenticationHandler)),
            context);
        return await handler.AuthenticateAsync();
    }
}
