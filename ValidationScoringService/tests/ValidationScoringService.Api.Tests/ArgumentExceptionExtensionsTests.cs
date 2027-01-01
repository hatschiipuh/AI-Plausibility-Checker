using ValidationScoringService.Api.Extensions;

namespace ValidationScoringService.Api.Tests;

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
        var exception = new ArgumentException("Question must not be empty.", "question");

        Assert.Contains("question", exception.Message);
        Assert.Equal("Question must not be empty.", exception.ClientMessage);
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
