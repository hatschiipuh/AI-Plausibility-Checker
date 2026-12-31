using BusinessService.Api.Managers;

namespace BusinessService.Api.Managers.Tests;

public sealed class UserOperationManagerTests
{
    [Fact]
    public async Task OperationsAreSerializedPerUserButNotAcrossUsers()
    {
        var manager = new UserOperationManager();
        var user = Guid.NewGuid();
        using var first = await manager.AcquireAsync(user, CancellationToken.None);
        var waiting = manager.AcquireAsync(user, CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        using var otherUser = await manager.AcquireAsync(Guid.NewGuid(), CancellationToken.None);

        first.Dispose();
        using var second = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(second);
    }
}
