namespace StoryTime.Application.Email;

public static class EmailComposer
{
    public static string ConfirmationUrl(string publicWebUrl, string email, string token)
    {
        var origin = publicWebUrl.Trim().TrimEnd('/');
        return $"{origin}/confirm-email?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";
    }

    public static string PasswordResetUrl(string publicWebUrl, string email, string token)
    {
        var origin = publicWebUrl.Trim().TrimEnd('/');
        return $"{origin}/reset-password?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";
    }

    public static string FamilyInviteUrl(string publicWebUrl, Guid membershipId)
    {
        var origin = publicWebUrl.Trim().TrimEnd('/');
        return $"{origin}/invite/{membershipId:D}";
    }

    public static EmailMessage Confirmation(string to, string siteName, string confirmUrl)
    {
        var subject = $"Confirm your {siteName} account";
        var plain =
            $"Welcome to {siteName}.\n\n" +
            "Open this link to confirm your email and activate your account:\n" +
            $"{confirmUrl}\n\n" +
            "If you did not create this account, you can ignore this message.";
        var html =
            $"<p>Welcome to <strong>{Escape(siteName)}</strong>.</p>" +
            "<p>Confirm your email to activate your account.</p>" +
            $"<p><a href=\"{Escape(confirmUrl)}\">Confirm email</a></p>" +
            $"<p style=\"color:#5a6b73;font-size:0.9rem\">If the button does not work, paste this URL into your browser:<br />{Escape(confirmUrl)}</p>" +
            "<p>If you did not create this account, you can ignore this message.</p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }

    public static EmailMessage PasswordReset(string to, string siteName, string resetUrl)
    {
        var subject = $"Reset your {siteName} password";
        var plain =
            $"We received a request to reset the password for your {siteName} account.\n\n" +
            "Open this link to choose a new password:\n" +
            $"{resetUrl}\n\n" +
            "If you did not request this, you can ignore this message. Your password will not change.";
        var html =
            $"<p>We received a request to reset the password for your <strong>{Escape(siteName)}</strong> account.</p>" +
            "<p>Open this link to choose a new password:</p>" +
            $"<p><a href=\"{Escape(resetUrl)}\">Reset password</a></p>" +
            $"<p style=\"color:#5a6b73;font-size:0.9rem\">If the button does not work, paste this URL into your browser:<br />{Escape(resetUrl)}</p>" +
            "<p>If you did not request this, you can ignore this message. Your password will not change.</p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }

    public static EmailMessage AccountDeletionScheduled(string to, string siteName, DateTimeOffset scheduledFor, string signInUrl)
    {
        var date = scheduledFor.UtcDateTime.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var subject = $"Your {siteName} account will be deleted on {date}";
        var plain =
            $"We received a request to delete your {siteName} account.\n\n" +
            $"Your account is now closed. On {date} it will be deleted for good, along with your stories, interviews, photos, and recordings.\n\n" +
            "Changed your mind, or did not ask for this? Sign in before then and choose Restore my account:\n" +
            $"{signInUrl}\n";
        var html =
            $"<p>We received a request to delete your <strong>{Escape(siteName)}</strong> account.</p>" +
            $"<p>Your account is now closed. On <strong>{Escape(date)}</strong> it will be deleted for good, along with your stories, interviews, photos, and recordings.</p>" +
            "<p>Changed your mind, or did not ask for this? Sign in before then and choose <strong>Restore my account</strong>.</p>" +
            $"<p><a href=\"{Escape(signInUrl)}\">Sign in</a></p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }

    public static EmailMessage SmtpTest(string to, string siteName)
    {
        var subject = $"{siteName} SMTP test";
        var plain =
            $"This is a test message from {siteName}.\n\n" +
            "If you received this, outbound email is configured correctly.";
        var html =
            $"<p>This is a test message from <strong>{Escape(siteName)}</strong>.</p>" +
            "<p>If you received this, outbound email is configured correctly.</p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }

    public static EmailMessage FamilyInvite(string to, string siteName, string familyName, string role, string inviteUrl)
    {
        var subject = $"You're invited to {familyName} on {siteName}";
        var plain =
            $"You've been invited to join {familyName} on {siteName} as {role}.\n\n" +
            "Sign in with this email address, then open:\n" +
            $"{inviteUrl}\n";
        var html =
            $"<p>You've been invited to join <strong>{Escape(familyName)}</strong> on {Escape(siteName)} as {Escape(role)}.</p>" +
            "<p>Sign in with this email address, then accept the invite.</p>" +
            $"<p><a href=\"{Escape(inviteUrl)}\">Open invite</a></p>" +
            $"<p style=\"color:#5a6b73;font-size:0.9rem\">If the button does not work, paste this URL into your browser:<br />{Escape(inviteUrl)}</p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }


    public static EmailMessage CoverageReminder(string to, string siteName, string topic, string prompt, string interviewUrl)
    {
        var subject = $"Campfire reminder: {topic}";
        var plain =
            $"A coverage question is ready on {siteName}.\n\n" +
            $"Topic: {topic}\n" +
            $"Ask: {prompt}\n\n" +
            $"Open Aria:\n{interviewUrl}\n";
        var html =
            $"<p>A coverage question is ready on <strong>{Escape(siteName)}</strong>.</p>" +
            $"<p><strong>{Escape(topic)}</strong></p>" +
            $"<p>{Escape(prompt)}</p>" +
            $"<p><a href=\"{Escape(interviewUrl)}\">Talk with Aria</a></p>";
        return new EmailMessage(to, subject, html, plain, siteName);
    }

    private static string Escape(string value) =>
        System.Net.WebUtility.HtmlEncode(value);
}
