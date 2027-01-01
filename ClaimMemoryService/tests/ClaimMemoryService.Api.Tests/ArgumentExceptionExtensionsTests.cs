using ClaimMemoryService.Api.Contracts;
using ClaimMemoryService.Api.Extensions;

namespace ClaimMemoryService.Api.Tests;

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

    [Fact]
    public async Task ManagerRejectsEmptyUserId()
    {
        await using var store = await TestStore.CreateAsync();
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.Manager.SearchAsync(Guid.Empty, new SearchRequest(), CancellationToken.None));
        Assert.Equal("userId", exception.ParamName);
    }
}
