using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using BusinessService.Api.Contracts;
using BusinessService.Api.Extensions;
using BusinessService.Api.Mappers;
using BusinessService.Api.Security;
using BusinessService.Domain;
using BusinessService.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Memory = BusinessService.Api.Clients.ClaimMemoryService;

namespace BusinessService.Api.Managers;

public sealed class AuthManager : IAuthManager
{
    private readonly BusinessDbContext dbContext;
    private readonly JwtSettings jwtSettings;
    private readonly Memory.IClaimMemoryServiceClient claimMemoryClient;
    private readonly UserOperationManager userOperationManager;
    private static readonly EmailAddressAttribute EmailFormat = new();

    private readonly PasswordHasher<User> passwordHasher = new();

    public AuthManager(
        BusinessDbContext dbContext,
        IOptions<JwtSettings> jwtOptions,
        Memory.IClaimMemoryServiceClient claimMemoryClient,
        UserOperationManager userOperationManager)
    {
        this.dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        this.jwtSettings = jwtOptions?.Value ?? throw new ArgumentNullException(nameof(jwtOptions));
        this.claimMemoryClient = claimMemoryClient ?? throw new ArgumentNullException(nameof(claimMemoryClient));
        this.userOperationManager = userOperationManager ?? throw new ArgumentNullException(nameof(userOperationManager));
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Email) ||
            string.IsNullOrWhiteSpace(request.DisplayName) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            throw new ArgumentException("Email, display name, and password are required.", nameof(request));
        }

        if (request.Password.Trim().Length < AuthInputLimits.MinimumPasswordCharacters)
        {
            throw new ArgumentException(
                $"Password must be at least {AuthInputLimits.MinimumPasswordCharacters} characters long.", nameof(request));
        }

        if (request.Password.Length > AuthInputLimits.MaximumPasswordCharacters)
        {
            throw new ArgumentException(
                $"Password must be at most {AuthInputLimits.MaximumPasswordCharacters} characters long.", nameof(request));
        }

        var normalizedEmail = NormalizeEmail(request.Email);
        if (normalizedEmail.Length > AuthInputLimits.MaximumEmailCharacters || !EmailFormat.IsValid(normalizedEmail))
        {
            throw new ArgumentException("Email must be a valid email address.", nameof(request));
        }

        var displayName = request.DisplayName.Trim();
        if (displayName.Length > AuthInputLimits.MaximumDisplayNameCharacters)
        {
            throw new ArgumentException(
                $"Display name must be at most {AuthInputLimits.MaximumDisplayNameCharacters} characters long.", nameof(request));
        }

        var userExists = await dbContext.Users.AnyAsync(
            user => user.Email == normalizedEmail,
            cancellationToken).ConfigureAwait(false);

        if (userExists)
        {
            throw new ConflictException("A user with this email already exists.");
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            DisplayName = displayName
        };

        user.PasswordHash = passwordHasher.HashPassword(user, request.Password);

        dbContext.Users.Add(user);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Two registrations with the same email can both pass the check above. The unique index
            // then rejects the one that is saved second.
            dbContext.Entry(user).State = EntityState.Detached;
            if (await dbContext.Users.AnyAsync(
                    existingUser => existingUser.Email == normalizedEmail, cancellationToken).ConfigureAwait(false))
            {
                throw new ConflictException("A user with this email already exists.");
            }

            throw;
        }

        return CreateAuthResponse(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new ArgumentException("Email and password are required.", nameof(request));
        }

        // An input beyond the limits cannot belong to an account, and hashing it would only cost time.
        if (request.Email.Length > AuthInputLimits.MaximumEmailCharacters
            || request.Password.Length > AuthInputLimits.MaximumPasswordCharacters)
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        var normalizedEmail = NormalizeEmail(request.Email);
        var user = await dbContext.Users.FirstOrDefaultAsync(
            existingUser => existingUser.Email == normalizedEmail,
            cancellationToken).ConfigureAwait(false);

        if (user is null || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        var verificationResult = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (verificationResult == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        if (verificationResult == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, request.Password);
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return CreateAuthResponse(user);
    }

    public async Task<UserModel> GetCurrentUserAsync(Guid currentUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(currentUserId);

        var user = await dbContext.Users.FirstOrDefaultAsync(
            existingUser => existingUser.Id == currentUserId,
            cancellationToken).ConfigureAwait(false);

        if (user is null)
        {
            throw new KeyNotFoundException("User not found.");
        }

        return UserMapper.ToModel(user);
    }

    public async Task DeleteCurrentUserAsync(Guid currentUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfEmpty(currentUserId);

        using var operation = await userOperationManager.AcquireAsync(currentUserId, cancellationToken).ConfigureAwait(false);
        var user = await dbContext.Users.FirstOrDefaultAsync(
            existingUser => existingUser.Id == currentUserId,
            cancellationToken).ConfigureAwait(false);

        if (user is null)
        {
            throw new KeyNotFoundException("User not found.");
        }

        await claimMemoryClient.DeleteAllForUserAsync(cancellationToken).ConfigureAwait(false);
        dbContext.Users.Remove(user);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private AuthResponse CreateAuthResponse(User user) =>
        new()
        {
            AccessToken = CreateAccessToken(user),
            User = UserMapper.ToModel(user)
        };

    private string CreateAccessToken(User user)
    {
        var claims = new List<Claim>
         {
             new(ClaimTypes.NameIdentifier, user.Id.ToString()),
             new(ClaimTypes.Name, user.DisplayName),
             new(ClaimTypes.Email, user.Email),
             new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
             new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
         };

        var signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SigningKey)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: jwtSettings.Issuer,
            audience: jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(jwtSettings.ExpirationMinutes),
            signingCredentials: signingCredentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
