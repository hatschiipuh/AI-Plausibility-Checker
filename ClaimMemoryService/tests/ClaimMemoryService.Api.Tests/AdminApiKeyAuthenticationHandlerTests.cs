using System.Reflection;
using System.Text.Encodings.Web;
using ClaimMemoryService.Api.Controllers;
using ClaimMemoryService.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ClaimMemoryService.Api.Tests;

public sealed class AdminApiKeyAuthenticationHandlerTests
{
    private const string AdminKey = "test-admin-key";

    [Fact]
    public async Task MissingKeyReturnsNoResult()
    {
        var result = await AuthenticateAsync();
        Assert.True(result.None);
    }

    [Fact]
    public async Task WrongKeyFails()
    {
        var result = await AuthenticateAsync("wrong");
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task MultipleKeysFail()
    {
        var result = await AuthenticateAsync(AdminKey, AdminKey);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task CorrectKeySucceeds()
    {
        var result = await AuthenticateAsync(AdminKey);
        Assert.True(result.Succeeded);
        Assert.True(result.Principal!.Identity!.IsAuthenticated);
        Assert.Equal(AdminApiKeyAuthenticationHandler.SchemeName, result.Ticket!.AuthenticationScheme);
    }

    [Fact]
    public void AdminControllerRequiresOnlyTheAdminScheme()
    {
        var authorize = Assert.Single(typeof(ClaimMemoryAdminController).GetCustomAttributes<AuthorizeAttribute>());
        Assert.Equal(AdminApiKeyAuthenticationHandler.SchemeName, authorize.AuthenticationSchemes);
        Assert.Empty(typeof(ClaimMemoryAdminController).GetMethods()
            .SelectMany(method => method.GetCustomAttributes<AuthorizeAttribute>()));
        Assert.Empty(typeof(ClaimMemoryAdminController).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods().Cast<MemberInfo>().Append(type))
            .SelectMany(member => member.GetCustomAttributes<AllowAnonymousAttribute>()));
    }

    private static async Task<AuthenticateResult> AuthenticateAsync(params string[] keys)
    {
        var options = new Mock<IOptionsMonitor<AuthenticationSchemeOptions>>();
        options.Setup(monitor => monitor.Get(It.IsAny<string>())).Returns(new AuthenticationSchemeOptions());
        var handler = new AdminApiKeyAuthenticationHandler(
            options.Object, NullLoggerFactory.Instance, UrlEncoder.Default,
            Options.Create(new AdminSettings { ApiKey = AdminKey }));
        var context = new DefaultHttpContext();
        if (keys.Length > 0)
        {
            context.Request.Headers[AdminApiKeyAuthenticationHandler.HeaderName] = keys;
        }

        await handler.InitializeAsync(
            new AuthenticationScheme(AdminApiKeyAuthenticationHandler.SchemeName, null, typeof(AdminApiKeyAuthenticationHandler)),
            context);
        return await handler.AuthenticateAsync();
    }
}
