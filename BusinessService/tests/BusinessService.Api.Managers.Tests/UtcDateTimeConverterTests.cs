using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BusinessService.Api.Managers.Tests;

// Uses SQLite because only a real database drops the kind of a DateTime.
public sealed class UtcDateTimeConverterTests
{
    [Fact]
    public async Task TimestampReadFromTheDatabaseIsUtc()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var createdAt = new DateTime(2027, 1, 1, 12, 30, 0, DateTimeKind.Utc);
        var validationId = await SeedValidationAsync(connection, createdAt);

        await using var dbContext = CreateDbContext(connection);
        var validation = await dbContext.Validations.Include(v => v.Steps).SingleAsync(v => v.Id == validationId);

        Assert.Equal(DateTimeKind.Utc, validation.CreatedAt.Kind);
        Assert.Equal(createdAt, validation.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, validation.Steps.Single().CreatedAt.Kind);
    }

    [Fact]
    public async Task LocalTimestampIsStoredAsUtc()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var createdAt = new DateTime(2027, 1, 1, 12, 30, 0, DateTimeKind.Utc);
        var validationId = await SeedValidationAsync(connection, createdAt.ToLocalTime());

        await using var dbContext = CreateDbContext(connection);
        var validation = await dbContext.Validations.SingleAsync(v => v.Id == validationId);

        Assert.Equal(createdAt, validation.CreatedAt);
    }

    private static async Task<Guid> SeedValidationAsync(SqliteConnection connection, DateTime createdAt)
    {
        await using var dbContext = CreateDbContext(connection);
        await dbContext.Database.EnsureCreatedAsync();
        var user = new User { Id = Guid.NewGuid(), Email = "user@example.com", DisplayName = "User" };
        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Question = "Question?",
            InitialAnswer = "Answer",
            CreatedAt = createdAt
        };
        validation.Steps.Add(new ValidationStep
        {
            Id = Guid.NewGuid(),
            ValidationId = validation.Id,
            Sequence = 1,
            CreatedAt = createdAt,
            Inquiry = validation.Question,
            UserAnswer = validation.InitialAnswer
        });
        dbContext.Users.Add(user);
        dbContext.Validations.Add(validation);
        await dbContext.SaveChangesAsync();

        return validation.Id;
    }

    private static BusinessDbContext CreateDbContext(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<BusinessDbContext>().UseSqlite(connection).Options);
}
