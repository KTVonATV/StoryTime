using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StoryTime.Api;
using StoryTime.Api.Endpoints;
using StoryTime.Application;
using StoryTime.Infrastructure;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddOpenApi();
builder.Services.AddHostedService<AccountPurgeWorker>();

ValidateSecurityConfiguration(builder);

builder.Services.AddCors(options =>
{
    options.AddPolicy("App", policy =>
        policy.AllowAnyHeader().AllowAnyMethod().WithOrigins(ResolveCorsOrigins(builder.Configuration)));
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Blazor Server calls the API from the web container IP — one shared partition for all UI users.
    // Keep public/internet IPs stricter; loosen Staging and configurable overrides.
    var isTesting = builder.Environment.IsEnvironment("Testing");
    var isProd = builder.Environment.IsProduction();
    var authLimit = builder.Configuration.GetValue(
        "RateLimiting:AuthPermitLimit",
        isTesting ? 10_000 : isProd ? 40 : 600);
    var authInternalLimit = builder.Configuration.GetValue(
        "RateLimiting:AuthInternalPermitLimit",
        isTesting ? 10_000 : isProd ? 400 : 2_000);
    var apiLimit = builder.Configuration.GetValue(
        "RateLimiting:ApiPermitLimit",
        isTesting ? 10_000 : isProd ? 180 : 1_200);
    options.AddPolicy("auth", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        var key = ip is null ? "anon"
            : IsPrivateOrLoopback(ip) ? "internal"
            : ip.ToString();
        var limit = key == "internal" ? authInternalLimit : authLimit;
        return RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
    options.AddPolicy("api", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? (IsPrivateOrLoopback(httpContext.Connection.RemoteIpAddress) ? "internal" : null)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "anon",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = apiLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddHealthChecks()
    .AddDbContextCheck<StoryTimeDbContext>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
    var useInMemory = app.Configuration.GetValue("UseInMemoryDatabase", false)
        || app.Environment.IsEnvironment("Testing");
    if (useInMemory || !db.Database.IsRelational())
    {
        await db.Database.EnsureCreatedAsync();
    }
    else
    {
        await db.Database.MigrateAsync();
    }

    await IdentityBootstrap.EnsureRolesAndAdminAsync(scope.ServiceProvider);
    await DemoDataSeeder.EnsureDemoDataAsync(scope.ServiceProvider);
    await PublicDemoSeeder.EnsurePublicDemoAsync(scope.ServiceProvider);
}

var exposeOpenApi = app.Environment.IsDevelopment()
    || app.Environment.IsEnvironment("Testing")
    || app.Configuration.GetValue("Swagger:Enabled", false);
if (exposeOpenApi)
    app.MapOpenApi();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.Use(async (ctx, next) =>
{
    SecurityHeaders.Apply(ctx);
    await next();
});

if (!app.Environment.IsEnvironment("Testing"))
    app.UseHttpsRedirection();
if (app.Environment.IsProduction())
    app.UseHsts();

app.UseCors("App");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<TwoFactorGateMiddleware>();
app.UseMiddleware<AccountDeletionGateMiddleware>();

app.MapHealthChecks("/health");
app.MapAuthEndpoints();
app.MapAdminEndpoints();
app.MapFamilyEndpoints();
app.MapArchiveEndpoints();
app.MapDemoEndpoints();

app.Run();

static bool IsPrivateOrLoopback(IPAddress? ip)
{
    if (ip is null) return false;
    if (IPAddress.IsLoopback(ip)) return true;
    if (ip.IsIPv4MappedToIPv6)
        ip = ip.MapToIPv4();
    if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        return false;
    var bytes = ip.GetAddressBytes();
    return bytes[0] == 10
        || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
        || (bytes[0] == 192 && bytes[1] == 168);
}

static string[] ResolveCorsOrigins(IConfiguration config)
{
    var configured = config.GetSection("Cors:Origins").Get<string[]>()
        ?? ["http://localhost:5200", "https://localhost:7200", "http://localhost:8080"];
    var origins = new HashSet<string>(
        configured.Where(o => !string.IsNullOrWhiteSpace(o)),
        StringComparer.OrdinalIgnoreCase);

    foreach (var origin in SiteBrand.CorsOriginsForDomain(config["Site:Domain"]))
        origins.Add(origin);

    return origins.ToArray();
}

static void ValidateSecurityConfiguration(WebApplicationBuilder builder)
{
    if (builder.Environment.IsEnvironment("Testing") || builder.Environment.IsDevelopment())
        return;

    var signingKey = builder.Configuration["Jwt:SigningKey"] ?? string.Empty;
    var insecureMarkers = new[] { "CHANGE_ME", "LOCAL_DEV", "TEST_ONLY", "storytime_dev" };
    if (signingKey.Length < 32 || insecureMarkers.Any(m => signingKey.Contains(m, StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("Production requires a strong Jwt:SigningKey (32+ chars, non-default).");

    var adminPassword = builder.Configuration["Admin:Password"] ?? string.Empty;
    var weakAdminMarkers = new[] { "Admin!Passw0rd", "CHANGE_ME", "password", "Password1" };
    if (string.IsNullOrWhiteSpace(adminPassword)
        || weakAdminMarkers.Any(m => adminPassword.Contains(m, StringComparison.OrdinalIgnoreCase)))
        throw new InvalidOperationException("Production requires a non-default Admin:Password.");
}

public partial class Program;
