using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using StoryTime.Application.Email;

namespace StoryTime.Infrastructure.Email;

/// <summary>
/// Sends via SMTP when configured (admin settings or env), otherwise logs like <see cref="LoggingEmailSender"/>.
/// </summary>
public sealed class ConfigurableEmailSender : IEmailSender
{
    private readonly IEmailSettingsProvider _settings;
    private readonly ILogger<ConfigurableEmailSender> _logger;

    public ConfigurableEmailSender(IEmailSettingsProvider settings, ILogger<ConfigurableEmailSender> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public async Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var options = await _settings.GetEffectiveAsync(cancellationToken);
        if (!options.IsSmtpConfigured)
        {
            _logger.LogInformation(
                "SMTP is not configured; email was not delivered. To={To} Subject={Subject} Body={Body}",
                message.To,
                message.Subject,
                message.PlainTextBody ?? message.HtmlBody);
            return false;
        }

        var fromAddress = string.IsNullOrWhiteSpace(options.FromAddress)
            ? "noreply@storiesbycampfire.com"
            : options.FromAddress.Trim();
        var fromName = message.FromName
            ?? (string.IsNullOrWhiteSpace(options.FromName) ? "Stories by Campfire" : options.FromName.Trim());

        try
        {
            var mimeMessage = new MimeMessage();
            mimeMessage.From.Add(new MailboxAddress(fromName, fromAddress));
            mimeMessage.To.Add(MailboxAddress.Parse(message.To));
            mimeMessage.Subject = message.Subject;

            var bodyBuilder = new BodyBuilder
            {
                HtmlBody = message.HtmlBody,
                TextBody = message.PlainTextBody ?? StripHtml(message.HtmlBody)
            };
            mimeMessage.Body = bodyBuilder.ToMessageBody();

            using var client = new SmtpClient();
            await client.ConnectAsync(options.SmtpHost!, options.SmtpPort, SocketOptions(options), cancellationToken);

            if (!string.IsNullOrWhiteSpace(options.Username) && !string.IsNullOrWhiteSpace(options.Password))
                await client.AuthenticateAsync(options.Username, options.Password, cancellationToken);

            await client.SendAsync(mimeMessage, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);

            _logger.LogInformation("Email sent to {Recipient}: {Subject}", message.To, message.Subject);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {Recipient}: {Subject}", message.To, message.Subject);
            return false;
        }
    }

    private static SecureSocketOptions SocketOptions(EmailOptions options)
    {
        if (!options.UseSsl)
            return SecureSocketOptions.None;
        return options.SmtpPort == 465
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html))
            return string.Empty;

        var text = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        return text.Trim();
    }
}
