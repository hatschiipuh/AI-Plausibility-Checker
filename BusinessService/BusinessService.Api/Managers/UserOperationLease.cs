namespace BusinessService.Api.Managers;

public sealed class UserOperationLease(UserOperationManager manager, Guid userId, UserOperationLock entry) : IDisposable
{
    private UserOperationManager? owner = manager;

    public void Dispose() => Interlocked.Exchange(ref owner, null)?.Release(userId, entry);
}
