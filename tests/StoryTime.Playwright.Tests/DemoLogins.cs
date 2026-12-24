namespace StoryTime.BrowserTests;

/// <summary>Local demo logins; set the variables when testing any other server.</summary>
internal static class DemoLogins
{
    public static string Demo => Environment.GetEnvironmentVariable("STORYTIME_DEMO_PASSWORD") ?? "StoryTime!Demo1";
    public static string Admin => Environment.GetEnvironmentVariable("STORYTIME_ADMIN_PASSWORD") ?? "Admin!Passw0rd";
}
