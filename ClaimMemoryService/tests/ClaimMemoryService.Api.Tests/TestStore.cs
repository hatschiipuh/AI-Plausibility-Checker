using ClaimMemoryService.Api.Clients;
using ClaimMemoryService.Api.Managers;
using ClaimMemoryService.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ClaimMemoryService.Api.Tests;

public sealed class TestStore : IAsyncDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public ClaimMemoryDbContext Db { get; private set; } = null!;
    public FakeEmbeddingClient Embeddings { get; } = new();
    public ClaimMemoryManager Manager { get; private set; } = null!;

    public static async Task<TestStore> CreateAsync(ILogger<ClaimMemoryManager>? logger = null)
    {
        var store = new TestStore();
        await store.connection.OpenAsync();
        store.Db = new ClaimMemoryDbContext(new DbContextOptionsBuilder<ClaimMemoryDbContext>()
            .UseSqlite(store.connection).Options);
        await store.Db.Database.EnsureCreatedAsync();
        store.Manager = new ClaimMemoryManager(
            store.Db,
            store.Embeddings,
            Options.Create(new EmbeddingSettings
            {
                Model = "test",
                InputType = "document",
                Dimensions = new Dictionary<string, int> { ["test"] = 2 }
            }),
            Options.Create(new SearchSettings()),
            logger ?? NullLogger<ClaimMemoryManager>.Instance);
        return store;
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await connection.DisposeAsync();
    }
}
