using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using BusinessService.Api.Clients.ClaimMemoryService;
using BusinessService.Api.Clients.ValidationScoringService;
using BusinessService.Api.Managers;
using BusinessService.Api.Security;
using BusinessService.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;


var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Business") ?? "Data Source=business.db";

builder.Services.AddHttpClient();
builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services.AddEndpointsApiExplorer();

// add swagger with auth scheme JWT
builder.Services.AddSwaggerGen(options =>
 {
     options.SwaggerDoc("v1", new OpenApiInfo
     {
         Title = "BusinessService API",
         Version = "v1"
     });

     options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
     {
         Name = "Authorization",
         Type = SecuritySchemeType.Http,
         Scheme = "bearer",
         BearerFormat = "JWT",
         In = ParameterLocation.Header,
         Description = "Enter a valid JWT bearer token."
     });

     options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
     {
         [new OpenApiSecuritySchemeReference("Bearer", document, null)] = new List<string>()
     });
 });

builder.Services
     .AddOptions<JwtSettings>()
     .Bind(builder.Configuration.GetSection("Jwt"))
     .ValidateDataAnnotations()
     .ValidateOnStart();

var jwtSettings = builder.Configuration.GetSection("Jwt").Get<JwtSettings>()
    ?? throw new InvalidOperationException("Missing config: Jwt");

builder.Services
     .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
     .AddJwtBearer(options =>
     {
         options.TokenValidationParameters = new TokenValidationParameters
         {
             ValidateIssuer = true,
             ValidateAudience = true,
             ValidateLifetime = true,
             ValidateIssuerSigningKey = true,
             ValidIssuer = jwtSettings.Issuer,
             ValidAudience = jwtSettings.Audience,
             IssuerSigningKey = new SymmetricSecurityKey(
                 Encoding.UTF8.GetBytes(jwtSettings.SigningKey)),
             ClockSkew = TimeSpan.Zero
         };

         // Rejects the token of an account that no longer exists.
         options.EventsType = typeof(AccountJwtBearerEvents);
     });
builder.Services.AddScoped<AccountJwtBearerEvents>();

builder.Services.AddAuthorization();

builder.Services.AddOptions<AuthRateLimitSettings>()
    .Bind(builder.Configuration.GetSection("AuthRateLimit"))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddOptions<ValidationRateLimitSettings>()
    .Bind(builder.Configuration.GetSection("ValidationRateLimit"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return ValueTask.CompletedTask;
    };

    // Slows down password guessing and mass registration. The limit applies per client address.
    options.AddPolicy(AuthRateLimitSettings.PolicyName, httpContext =>
    {
        var settings = httpContext.RequestServices.GetRequiredService<IOptions<AuthRateLimitSettings>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PermitLimit,
                Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                QueueLimit = 0
            });
    });

    // Bounds the LLM and embedding calls that one account can cause. The limit applies per user.
    options.AddPolicy(ValidationRateLimitSettings.PolicyName, httpContext =>
    {
        var settings = httpContext.RequestServices.GetRequiredService<IOptions<ValidationRateLimitSettings>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.PermitLimit,
                Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                QueueLimit = 0
            });
    });
});

// Behind the reverse proxy of the Compose stack every connection comes from the proxy. The address
// of the client is the last entry of X-Forwarded-For, which the proxy appends itself.
var reverseProxySettings = builder.Configuration.GetSection("ReverseProxy").Get<ReverseProxySettings>()
    ?? new ReverseProxySettings();
if (reverseProxySettings.TrustForwardedHeaders)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    });
}
builder.Services.AddSingleton<UserOperationManager>();
builder.Services.AddScoped<IAuthManager, AuthManager>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddOptions<ClaimMemorySettings>()
    .Bind(builder.Configuration.GetSection("ClaimMemory"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddDbContext<BusinessDbContext>(options =>
    options.UseSqlite(connectionString));

var validationScoringBaseUrl =
    builder.Configuration["ValidationScoringService:BaseUrl"]
    ?? throw new InvalidOperationException("Missing config: ValidationScoringService:BaseUrl");

builder.Services.AddOptions<ValidationScoringServiceSettings>()
    .Bind(builder.Configuration.GetSection("ValidationScoringService"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddHttpClient("ValidationScoringService", (services, client) =>
{
    var settings = services.GetRequiredService<IOptions<ValidationScoringServiceSettings>>().Value;
    client.BaseAddress = new Uri(validationScoringBaseUrl);
    client.DefaultRequestHeaders.Add(ValidationScoringServiceSettings.ApiKeyHeaderName, settings.ApiKey);
});

builder.Services.AddScoped<IValidationScoringServiceClient>(sp =>
{
    var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
    var httpClient = httpClientFactory.CreateClient("ValidationScoringService");

    return new ValidationScoringServiceClient(
        httpClient);
});

var claimMemoryBaseUrl = builder.Configuration["ClaimMemoryService:BaseUrl"]
    ?? throw new InvalidOperationException("Missing config: ClaimMemoryService:BaseUrl");
builder.Services.AddHttpClient("ClaimMemoryService", (services, client) =>
{
    var settings = services.GetRequiredService<IOptions<ClaimMemorySettings>>().Value;
    client.BaseAddress = new Uri(claimMemoryBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
});
builder.Services.AddScoped<IClaimMemoryServiceClient>(sp =>
{
    var client = sp.GetRequiredService<IHttpClientFactory>().CreateClient("ClaimMemoryService");
    var request = sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.Request;
    if (request is not null && request.Headers.TryGetValue("Authorization", out var authorization))
    {
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization.ToArray());
    }

    return new ClaimMemoryServiceClient(client);
});
builder.Services.AddScoped<ClaimMemoryManager>();

builder.Services.AddScoped<IBusinessServiceManager, BusinessServiceManager>();


var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<BusinessDbContext>();
    dbContext.Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();

    // Only the local launch profiles offer HTTPS. In a deployment the reverse proxy terminates TLS
    // and redirects.
    app.UseHttpsRedirection();
}

if (reverseProxySettings.TrustForwardedHeaders)
{
    app.UseForwardedHeaders();
}

app.UseAuthentication();
app.UseAuthorization();

// After the authentication, because the validation policy is keyed by the user of the token.
app.UseRateLimiter();

app.MapControllers();

// Reports only that the service itself runs. A neighbouring service or the LLM provider that is
// down must not mark this one as unhealthy.
app.MapHealthChecks("/health");

app.Run();
