using Microsoft.Extensions.Logging;

namespace StoryTime.Application.Email;

/// <summary>
/// Used when SMTP is not configured, so tests and local runs do not need a mail server.
/// The body holds sign-in and password-reset links, so it is only logged at Debug level.
/// </summary>
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        LogUndelivered(logger, message);
        return Task.FromResult(false);
    }

    public static void LogUndelivered(ILogger logger, EmailMessage message)
    {
        logger.LogInformation("SMTP is not configured; an email was not delivered. Subject={Subject}", message.Subject);
        logger.LogDebug("Undelivered email body: {Body}", message.PlainTextBody ?? message.HtmlBody);
    }
}
