using FluentAssertions;
using Microsoft.Extensions.Logging;
using StoryTime.Application.Email;

namespace StoryTime.Application.Tests;

public class UndeliveredEmailLogTests
{
    [Theory]
    [InlineData(LogLevel.Information, false)]
    [InlineData(LogLevel.Debug, true)]
    public async Task Links_are_only_logged_at_debug_level(LogLevel level, bool expected)
    {
        var logger = new ListLogger(level);
        var message = EmailComposer.Confirmation("a@example.com", "Site", "https://example.com/confirm-email?token=secret-token");

        (await new LoggingEmailSender(logger).SendAsync(message)).Should().BeFalse();

        var text = string.Join("\n", logger.Lines);
        text.Should().Contain("not delivered");
        text.Contains("secret-token").Should().Be(expected);
    }

    private sealed class ListLogger(LogLevel minimum) : ILogger<LoggingEmailSender>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Lines.Add(formatter(state, exception));
        }
    }
}
