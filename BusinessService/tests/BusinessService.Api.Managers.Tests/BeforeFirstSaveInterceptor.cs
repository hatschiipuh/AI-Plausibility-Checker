using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BusinessService.Api.Managers.Tests;

// Runs an action between the checks of a manager and its first save, which is the moment at which
// a concurrent request can change the database.
public sealed class BeforeFirstSaveInterceptor(Func<Task> action) : SaveChangesInterceptor
{
    private bool hasRun;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (!hasRun)
        {
            hasRun = true;
            await action();
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
