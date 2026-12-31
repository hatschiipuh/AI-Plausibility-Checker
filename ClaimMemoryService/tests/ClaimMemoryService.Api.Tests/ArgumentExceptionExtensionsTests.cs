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
    public async Task ManagerRejectsEmptyUserId()
    {
        await using var store = await TestStore.CreateAsync();
        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            store.Manager.SearchAsync(Guid.Empty, new SearchRequest(), CancellationToken.None));
        Assert.Equal("userId", exception.ParamName);
    }
}
