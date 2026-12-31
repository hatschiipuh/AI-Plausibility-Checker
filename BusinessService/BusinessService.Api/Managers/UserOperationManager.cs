namespace BusinessService.Api.Managers;

// Serializes ValidateStep and account deletion per user. Without it, a ValidateStep that is
// still waiting for the LLM could write claims to the ClaimMemoryService after the account
// was deleted, and those claims would never be removed.
public sealed class UserOperationManager
{
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, UserOperationLock> locks = [];

    public async Task<UserOperationLease> AcquireAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A valid user ID is required.", nameof(userId));
        }

        UserOperationLock entry;
        lock (gate)
        {
            if (!locks.TryGetValue(userId, out entry!))
            {
                entry = new UserOperationLock();
                locks.Add(userId, entry);
            }

            entry.References++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new UserOperationLease(this, userId, entry);
        }
        catch
        {
            RemoveReference(userId, entry, false);
            throw;
        }
    }

    internal void Release(Guid userId, UserOperationLock entry) => RemoveReference(userId, entry, true);

    private void RemoveReference(Guid userId, UserOperationLock entry, bool acquired)
    {
        lock (gate)
        {
            if (acquired)
            {
                entry.Semaphore.Release();
            }

            entry.References--;
            if (entry.References == 0)
            {
                locks.Remove(userId);
                entry.Semaphore.Dispose();
            }
        }
    }
}
