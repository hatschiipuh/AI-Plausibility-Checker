using ClaimMemoryService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimMemoryService.Infrastructure;

public sealed class ClaimMemoryDbContext(DbContextOptions<ClaimMemoryDbContext> options) : DbContext(options)
{
    public DbSet<Claim> Claims => Set<Claim>();

    // Applies to every DateTime column, including columns added later.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ClaimMemoryDbContext).Assembly);
}
