using System.Text;
using FluentAssertions;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class JwtExpiryTests
{
    [Fact]
    public void Empty_Token_Is_Not_Parsed_As_Expired_Claim()
    {
        JwtExpiry.IsExpired(null).Should().BeFalse();
        JwtExpiry.IsExpired("").Should().BeFalse();
        JwtExpiry.IsExpired("not-a-jwt").Should().BeFalse();
    }

    [Fact]
    public void Past_Exp_Is_Expired()
    {
        var token = TokenWithExp(DateTimeOffset.UnixEpoch.ToUnixTimeSeconds() + 60);
        JwtExpiry.IsExpired(token, DateTimeOffset.UnixEpoch.AddHours(1)).Should().BeTrue();
    }

    [Fact]
    public void Future_Exp_Is_Live()
    {
        var token = TokenWithExp(DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds());
        JwtExpiry.IsExpired(token).Should().BeFalse();
    }

    [Fact]
    public void Clock_Skew_Treats_Almost_Expired_As_Expired()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(3);
        var token = TokenWithExp(now.ToUnixTimeSeconds() + 10);
        JwtExpiry.IsExpired(token, now).Should().BeTrue();
    }

    static string TokenWithExp(long expUnix)
    {
        string B64Url(string json)
        {
            var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
            return raw.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        var header = B64Url("""{"alg":"none"}""");
        var payload = B64Url($$"""{"exp":{{expUnix}}}""");
        return $"{header}.{payload}.sig";
    }
}
