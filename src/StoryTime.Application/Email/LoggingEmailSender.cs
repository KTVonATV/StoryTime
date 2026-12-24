using Microsoft.Extensions.Logging;

namespace StoryTime.Application.Email;

/// <summary>
/// Used when SMTP is not configured. Logs the message (including links) so operators
/// can still complete confirmation in logs, and so tests do not need a mail server.
/// </summary>
public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "SMTP is not configured; email was not delivered. To={To} Subject={Subject} Body={Body}",
            message.To,
            message.Subject,
            message.PlainTextBody ?? message.HtmlBody);
        return Task.FromResult(false);
    }
}
