using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization;
using ClaimMemoryService.Api.Clients;
using ClaimMemoryService.Api.Managers;
using ClaimMemoryService.Api.Security;
using ClaimMemoryService.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "ClaimMemoryService API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document, null)] = []
    });
});

builder.Services.AddOptions<JwtSettings>()
    .Bind(builder.Configuration.GetSection("Jwt")).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<AdminSettings>()
    .Bind(builder.Configuration.GetSection("Admin")).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<PerplexitySettings>()
    .Bind(builder.Configuration.GetSection("Perplexity")).ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddOptions<EmbeddingSettings>()
    .Bind(builder.Configuration.GetSection("Embedding"))
    .ValidateDataAnnotations()
    // Claims are embedded as "document" both when they are stored and when they are searched.
    // A search compares a claim with stored claims, so both sides are statements of the same kind;
    // the Embeddings API reserves "query" for text that a user types to search. Another input type
    // would compare vectors of different roles with the stored ones, so the service refuses to start.
    .Validate(settings => settings.InputType == "document"
        && settings.Dimensions.TryGetValue(settings.Model, out var dimensions) && dimensions > 0,
        "A document input type and a positive dimension for the configured model are required.")
    .ValidateOnStart();
builder.Services.AddOptions<SearchSettings>()
    .Bind(builder.Configuration.GetSection("Search")).ValidateDataAnnotations().ValidateOnStart();

var jwtSettings = builder.Configuration.GetSection("Jwt").Get<JwtSettings>()
    ?? throw new InvalidOperationException("Missing config: Jwt");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings.Issuer,
        ValidAudience = jwtSettings.Audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SigningKey)),
        ClockSkew = TimeSpan.Zero
    };
}).AddScheme<AuthenticationSchemeOptions, AdminApiKeyAuthenticationHandler>(
    AdminApiKeyAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<ClaimMemoryDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("ClaimMemory") ?? "Data Source=claimmemory.db"));
builder.Services.AddHttpClient<IEmbeddingClient, EmbeddingPerplexityClient>((services, client) =>
{
    var settings = services.GetRequiredService<IOptions<PerplexitySettings>>().Value;
    client.BaseAddress = new Uri(settings.BaseUrl);
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);

    // The resilience pipeline below limits the duration of a call.
    client.Timeout = Timeout.InfiniteTimeSpan;
})
    // Defaults: 10 seconds per attempt, 30 seconds in total, and three retries with exponential
    // backoff after a timeout, a network error, or the status 408, 429, or 5xx.
    .AddStandardResilienceHandler();
builder.Services.AddScoped<IClaimMemoryManager, ClaimMemoryManager>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<ClaimMemoryDbContext>().Database.Migrate();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseHttpsRedirection();
app.MapControllers();

// Reports only that the service itself runs. A neighbouring service or the LLM provider that is
// down must not mark this one as unhealthy.
app.MapHealthChecks("/health");

app.Run();
