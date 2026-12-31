using ClaimMemoryService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimMemoryService.Infrastructure;

public sealed class ClaimMemoryDbContext(DbContextOptions<ClaimMemoryDbContext> options) : DbContext(options)
{
    public DbSet<Claim> Claims => Set<Claim>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ClaimMemoryDbContext).Assembly);
}
