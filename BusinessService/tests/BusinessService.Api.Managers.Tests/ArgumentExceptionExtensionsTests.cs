using BusinessService.Api.Extensions;

namespace BusinessService.Api.Managers.Tests;

public sealed class ArgumentExceptionExtensionsTests
{
    [Fact]
    public void EmptyGuidThrowsWithCallerParameterName()
    {
        var validationId = Guid.Empty;
        var exception = Assert.Throws<ArgumentException>(() => ArgumentException.ThrowIfEmpty(validationId));
        Assert.Equal(nameof(validationId), exception.ParamName);
    }

    [Fact]
    public void NonEmptyGuidDoesNotThrow()
    {
        ArgumentException.ThrowIfEmpty(Guid.NewGuid());
    }

    [Fact]
    public void ClientMessageOmitsTheParameterName()
    {
        var exception = new ArgumentException("User answer is required.", "request");

        Assert.Contains("request", exception.Message);
        Assert.Equal("User answer is required.", exception.ClientMessage);
    }

    [Fact]
    public void ClientMessageOfGuardOmitsTheParameterName()
    {
        string? request = null;
        var exception = Assert.Throws<ArgumentNullException>(() => ArgumentNullException.ThrowIfNull(request));

        Assert.DoesNotContain("request", exception.ClientMessage);
        Assert.DoesNotContain("Parameter", exception.ClientMessage);
    }

    [Fact]
    public void ClientMessageWithoutParameterNameIsUnchanged()
    {
        Assert.Equal("Too many claims.", new ArgumentException("Too many claims.").ClientMessage);
    }
}
