using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.HttpOverrides;
using StoryTime.Web;
using StoryTime.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddHubOptions(options =>
    {
        // Fallback recordings still travel Browser → circuit → API when the
        // /bff/transcribe path fails. Default 32 KB truncates a few seconds of Opus.
        options.MaximumReceiveMessageSize = 8 * 1024 * 1024;
        options.ClientTimeoutInterval = TimeSpan.FromSeconds(90);
        options.HandshakeTimeout = TimeSpan.FromSeconds(30);
        options.KeepAliveInterval = TimeSpan.FromSeconds(10);
    })
    .AddCircuitOptions(options =>
    {
        options.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(3);
        options.JSInteropDefaultCallTimeout = TimeSpan.FromMinutes(2);
    });

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuthState>();
builder.Services.AddScoped<SiteBrandState>();
builder.Services.AddScoped<BrowserTimeZone>();
builder.Services.AddHttpClient<ApiClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5080");
    client.Timeout = Timeout.InfiniteTimeSpan; // ApiUnavailableHandler sets the limit.
}).AddHttpMessageHandler(() => new ApiUnavailableHandler());
builder.Services.AddSpeechBff(builder.Configuration);
builder.Services.Configure<UmamiOptions>(builder.Configuration.GetSection(UmamiOptions.SectionName));

var app = builder.Build();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found");
// TLS terminates at the edge proxy. The container only serves HTTP, so a
// redirect here turns WebSocket upgrades into dead 200s/307s.
if (app.Environment.IsDevelopment())
    app.UseHttpsRedirection();
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var path = ctx.Request.Path.Value ?? "";
        if (path.Equals("/speech.js", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/permissions.js", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            ctx.Response.Headers["Pragma"] = "no-cache";
        }
        return Task.CompletedTask;
    });
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(self), geolocation=()";
    var umami = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<UmamiOptions>>().Value;
    ctx.Response.Headers["Content-Security-Policy"] = SecurityHeaders.BuildContentSecurityPolicy(umami.ScriptOrigin);
    await next();
});
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/bff"),
    branch => branch.UseAntiforgery());
app.MapSpeechBff();
app.MapExportBff();
app.MapRecordingBff();
app.MapGet("/manifest.webmanifest", (IConfiguration config) =>
    Results.Json(
        PwaManifest.Create(config["Site:Name"], config["Site:Domain"], config["Site:Tagline"]),
        contentType: PwaManifest.ContentType));
app.MapStaticAssets();
app.MapRazorComponents<StoryTime.Web.Components.App>()
    .AddInteractiveServerRenderMode()
    .Add(endpoint =>
    {
        var dispatcher = endpoint.Metadata.OfType<HttpConnectionDispatcherOptions>().FirstOrDefault();
        if (dispatcher is null)
            return;

        // OpenResty in front of the public host 504s ~90s held requests (default
        // long-poll timeout). Finish polls first so the interview circuit stays up
        // when WebSocket upgrades are stripped.
        dispatcher.LongPolling.PollTimeout = TimeSpan.FromSeconds(15);
        // Recordings travel the same SignalR connection; default 65 KB buffers
        // drop a few seconds of Opus the same way a 32 KB hub limit did.
        dispatcher.ApplicationMaxBufferSize = 8 * 1024 * 1024;
        dispatcher.TransportMaxBufferSize = 8 * 1024 * 1024;
    });

app.Run();

public partial class Program;
