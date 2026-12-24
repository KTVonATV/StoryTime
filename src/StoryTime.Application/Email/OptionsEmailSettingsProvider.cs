using Microsoft.Extensions.Options;

namespace StoryTime.Application.Email;

/// <summary>Config-only email settings — used when Infrastructure SMTP settings are not registered (tests).</summary>
public sealed class OptionsEmailSettingsProvider(IOptions<EmailOptions> options) : IEmailSettingsProvider
{
    public Task<EmailOptions> GetEffectiveAsync(CancellationToken ct = default) =>
        Task.FromResult(options.Value);
}
