namespace StoryTime.Application.Email;

public interface IEmailSettingsProvider
{
    Task<EmailOptions> GetEffectiveAsync(CancellationToken ct = default);
}
