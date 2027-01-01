using BusinessService.Api.Clients.ClaimMemoryService;
using BusinessService.Api.Contracts;
using BusinessService.Api.Security;
using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace BusinessService.Api.Managers.Tests;

public sealed class AuthManagerTests
{
    [Fact]
    public async Task RegisterAsync_CreatesUser_WhenRequestIsValid()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var request = new RegisterRequest
        {
            Email = "Jane.Doe@Example.com",
            DisplayName = "Jane Doe",
            Password = "supersecret123"
        };

        var response = await authManager.RegisterAsync(request, CancellationToken.None);

        Assert.NotNull(response.AccessToken);
        Assert.Equal("jane.doe@example.com", response.User.Email);
        Assert.Equal("Jane Doe", response.User.DisplayName);

        var storedUser = await dbContext.Users.SingleAsync();
        Assert.Equal("jane.doe@example.com", storedUser.Email);
        Assert.NotEqual(request.Password, storedUser.PasswordHash);
    }

    [Theory]
    [InlineData("", "Jane Doe", "supersecret123")]
    [InlineData("jane@example.com", "", "supersecret123")]
    [InlineData("jane@example.com", "Jane Doe", "")]
    public async Task RegisterAsync_ThrowsArgumentException_WhenRequiredFieldsMissing(
        string email, string displayName, string password)
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var request = new RegisterRequest
        {
            Email = email,
            DisplayName = displayName,
            Password = password
        };

        await Assert.ThrowsAsync<ArgumentException>(() => authManager.RegisterAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task RegisterAsync_ThrowsArgumentException_WhenPasswordTooShort()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var request = new RegisterRequest
        {
            Email = "jane@example.com",
            DisplayName = "Jane Doe",
            Password = "short"
        };

        await Assert.ThrowsAsync<ArgumentException>(() => authManager.RegisterAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task RegisterAsync_ThrowsConflictException_WhenEmailAlreadyExists()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var request = new RegisterRequest
        {
            Email = "jane@example.com",
            DisplayName = "Jane Doe",
            Password = "supersecret123"
        };

        await authManager.RegisterAsync(request, CancellationToken.None);

        var duplicateRequest = new RegisterRequest
        {
            Email = "JANE@example.com",
            DisplayName = "Jane Doe Again",
            Password = "anothersecret123"
        };

        await Assert.ThrowsAsync<ConflictException>(() => authManager.RegisterAsync(duplicateRequest, CancellationToken.None));
    }

    [Fact]
    public async Task RegisterAsync_ThrowsConflictException_WhenAConcurrentRegistrationIsSavedFirst()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<BusinessDbContext>().UseSqlite(connection).Options;
        await using (var setup = new BusinessDbContext(options))
        {
            await setup.Database.MigrateAsync();
        }

        // The competing registration passes between the check for an existing user and the save.
        var competitor = new BeforeFirstSaveInterceptor(async () =>
        {
            await using var other = new BusinessDbContext(options);
            other.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = "jane@example.com",
                DisplayName = "Jane Doe",
                PasswordHash = "hash"
            });
            await other.SaveChangesAsync();
        });
        await using var dbContext = new BusinessDbContext(
            new DbContextOptionsBuilder<BusinessDbContext>().UseSqlite(connection).AddInterceptors(competitor).Options);
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<ConflictException>(() => authManager.RegisterAsync(
            new RegisterRequest { Email = "Jane@Example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None));

        Assert.Equal(1, await dbContext.Users.CountAsync());
        Assert.Empty(dbContext.ChangeTracker.Entries());
    }

    [Fact]
    public async Task RegisterAsync_RethrowsASaveFailure_WhenTheEmailIsNotTaken()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var failure = new BeforeFirstSaveInterceptor(() => throw new DbUpdateException("The database is not writable."));
        await using var dbContext = new BusinessDbContext(
            new DbContextOptionsBuilder<BusinessDbContext>().UseSqlite(connection).AddInterceptors(failure).Options);
        await dbContext.Database.MigrateAsync();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<DbUpdateException>(() => authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None));
    }

    [Theory]
    [InlineData("jane", "Jane Doe", "supersecret123")]
    [InlineData("jane@", "Jane Doe", "supersecret123")]
    [InlineData("jane@example.com", "Jane Doe", "        ")]
    public async Task RegisterAsync_ThrowsArgumentException_WhenTheInputIsMalformed(
        string email, string displayName, string password)
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(() => authManager.RegisterAsync(
            new RegisterRequest { Email = email, DisplayName = displayName, Password = password },
            CancellationToken.None));
    }

    [Theory]
    [InlineData(AuthInputLimits.MaximumEmailCharacters + 1, 10, 12)]
    [InlineData(20, AuthInputLimits.MaximumDisplayNameCharacters + 1, 12)]
    [InlineData(20, 10, AuthInputLimits.MaximumPasswordCharacters + 1)]
    public async Task RegisterAsync_ThrowsArgumentException_WhenAFieldIsTooLong(
        int emailLength, int displayNameLength, int passwordLength)
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);
        const string domain = "@example.com";

        await Assert.ThrowsAsync<ArgumentException>(() => authManager.RegisterAsync(
            new RegisterRequest
            {
                Email = new string('a', emailLength - domain.Length) + domain,
                DisplayName = new string('n', displayNameLength),
                Password = new string('p', passwordLength)
            },
            CancellationToken.None));
        Assert.Empty(dbContext.Users);
    }

    [Fact]
    public async Task RegisterAsync_AcceptsFieldsAtTheirMaximumLength()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);
        const string domain = "@example.com";

        var response = await authManager.RegisterAsync(
            new RegisterRequest
            {
                Email = new string('a', AuthInputLimits.MaximumEmailCharacters - domain.Length) + domain,
                DisplayName = new string('n', AuthInputLimits.MaximumDisplayNameCharacters),
                Password = new string('p', AuthInputLimits.MaximumPasswordCharacters)
            },
            CancellationToken.None);

        Assert.Equal(AuthInputLimits.MaximumEmailCharacters, response.User.Email.Length);
    }

    [Theory]
    [InlineData(AuthInputLimits.MaximumEmailCharacters + 1, 12)]
    [InlineData(20, AuthInputLimits.MaximumPasswordCharacters + 1)]
    public async Task LoginAsync_ThrowsUnauthorizedAccessException_WhenTheInputExceedsTheLimits(
        int emailLength, int passwordLength)
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authManager.LoginAsync(
            new LoginRequest { Email = new string('a', emailLength), Password = new string('p', passwordLength) },
            CancellationToken.None));
    }

    [Fact]
    public async Task LoginAsync_ReturnsAuthResponse_WhenCredentialsAreValid()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var response = await authManager.LoginAsync(
            new LoginRequest { Email = "jane@example.com", Password = "supersecret123" },
            CancellationToken.None);

        Assert.NotNull(response.AccessToken);
        Assert.Equal("jane@example.com", response.User.Email);
    }

    [Fact]
    public async Task LoginAsync_ThrowsUnauthorizedAccessException_WhenUserDoesNotExist()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var request = new LoginRequest { Email = "unknown@example.com", Password = "supersecret123" };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authManager.LoginAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task LoginAsync_ThrowsUnauthorizedAccessException_WhenPasswordIsWrong()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var request = new LoginRequest { Email = "jane@example.com", Password = "wrongpassword" };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authManager.LoginAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task GetCurrentUserAsync_ReturnsUser_WhenUserExists()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var registerResponse = await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var user = await authManager.GetCurrentUserAsync(registerResponse.User.Id, CancellationToken.None);

        Assert.Equal(registerResponse.User.Id, user.Id);
        Assert.Equal("jane@example.com", user.Email);
    }

    [Fact]
    public async Task GetCurrentUserAsync_ThrowsKeyNotFoundException_WhenUserDoesNotExist()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => authManager.GetCurrentUserAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task GetCurrentUserAsync_ThrowsArgumentException_WhenCurrentUserIdIsEmpty()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(
            () => authManager.GetCurrentUserAsync(Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_RemovesUser_WhenUserExists()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var registerResponse = await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        await authManager.DeleteCurrentUserAsync(registerResponse.User.Id, CancellationToken.None);

        var userExists = await dbContext.Users.AnyAsync(user => user.Id == registerResponse.User.Id);
        Assert.False(userExists);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_RemovesValidationsAndSteps_WhenUserHasValidations()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        var registerResponse = await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        var validation = new Validation
        {
            Id = Guid.NewGuid(),
            UserId = registerResponse.User.Id,
            Question = "Is this true?",
            InitialAnswer = "Yes",
            CreatedAt = DateTime.UtcNow,
            IsCompleted = false
        };
        dbContext.Validations.Add(validation);
        await dbContext.SaveChangesAsync();

        await authManager.DeleteCurrentUserAsync(registerResponse.User.Id, CancellationToken.None);

        var validationExists = await dbContext.Validations.AnyAsync(v => v.Id == validation.Id);
        Assert.False(validationExists);
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ThrowsKeyNotFoundException_WhenUserDoesNotExist()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => authManager.DeleteCurrentUserAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_ThrowsArgumentException_WhenCurrentUserIdIsEmpty()
    {
        await using var dbContext = CreateDbContext();
        var authManager = CreateAuthManager(dbContext);

        await Assert.ThrowsAsync<ArgumentException>(
            () => authManager.DeleteCurrentUserAsync(Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_LeavesUserWhenClaimMemoryFails()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<IClaimMemoryServiceClient>();
        memory.Setup(client => client.DeleteAllForUserAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("unavailable"));
        var authManager = CreateAuthManager(dbContext, memory.Object);
        var registered = await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            authManager.DeleteCurrentUserAsync(registered.User.Id, CancellationToken.None));
        Assert.True(await dbContext.Users.AnyAsync(user => user.Id == registered.User.Id));
    }

    [Fact]
    public async Task DeleteCurrentUserAsync_LeavesUserWhenClaimMemoryReturnsHttpError()
    {
        await using var dbContext = CreateDbContext();
        var memory = new Mock<IClaimMemoryServiceClient>();
        memory.Setup(client => client.DeleteAllForUserAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ApiException("failed", 502, "", new Dictionary<string, IEnumerable<string>>(), null!));
        var authManager = CreateAuthManager(dbContext, memory.Object);
        var registered = await authManager.RegisterAsync(
            new RegisterRequest { Email = "jane@example.com", DisplayName = "Jane Doe", Password = "supersecret123" },
            CancellationToken.None);

        await Assert.ThrowsAsync<ApiException>(() =>
            authManager.DeleteCurrentUserAsync(registered.User.Id, CancellationToken.None));
        Assert.True(await dbContext.Users.AnyAsync(user => user.Id == registered.User.Id));
    }

    private static AuthManager CreateAuthManager(BusinessDbContext dbContext, IClaimMemoryServiceClient? memoryClient = null)
    {
        var jwtSettings = new JwtSettings
        {
            Issuer = "BusinessService",
            Audience = "ClientApp",
            SigningKey = "unit-test-signing-key-with-enough-length",
            ExpirationMinutes = 120
        };

        return new AuthManager(dbContext, Options.Create(jwtSettings),
            memoryClient ?? Mock.Of<IClaimMemoryServiceClient>(), new UserOperationManager());
    }

    private static BusinessDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<BusinessDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BusinessDbContext(options);
    }
}
