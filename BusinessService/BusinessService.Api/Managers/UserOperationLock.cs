namespace BusinessService.Api.Managers;

public sealed class UserOperationLock
{
    public SemaphoreSlim Semaphore { get; } = new(1, 1);
    public int References { get; set; }
}
