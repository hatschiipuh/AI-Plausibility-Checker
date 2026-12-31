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
}
