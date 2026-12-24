using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace StoryTime.Web.Tests;

public class StoryTimeWebFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseContentRoot(WebContentRoot.Find());
        builder.UseWebRoot(Path.Combine(WebContentRoot.Find(), "wwwroot"));
        builder.UseSetting("Site:Domain", "storiesbycampfire.com");
        builder.UseSetting("Site:Name", "Stories by Campfire");
        builder.UseSetting("Site:Tagline", "An AI that spends decades getting to know you.");
        builder.UseSetting("ApiBaseUrl", "http://127.0.0.1:9");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Testing",
                ["Site:Domain"] = "storiesbycampfire.com",
                ["Site:Name"] = "Stories by Campfire",
                ["Site:Tagline"] = "An AI that spends decades getting to know you.",
                ["ApiBaseUrl"] = "http://127.0.0.1:9"
            });
        });
        builder.UseStaticWebAssets();
    }

    protected override void ConfigureClient(HttpClient client)
    {
        client.BaseAddress = new Uri("http://localhost");
    }
}

public static class WebContentRoot
{
    public static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "StoryTime.Web");
            if (File.Exists(Path.Combine(candidate, "wwwroot", "sw.js")))
                return candidate;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate src/StoryTime.Web (looked for wwwroot/sw.js).");
    }

    public static string Wwwroot => Path.Combine(Find(), "wwwroot");
}
