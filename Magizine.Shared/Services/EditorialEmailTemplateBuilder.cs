using System.Net;
using System.Text;

namespace Magizine.Shared.Services;

/// <summary>
/// Builds transactional <see cref="EmailMessage"/> payloads with both plain-text fallback
/// and clean <c>room252</c> editorial HTML templates. All dynamic values are HTML-encoded.
/// </summary>
public static class EditorialEmailTemplateBuilder
{
    public static EmailMessage BuildVerifyEmail(string toEmail, string verifyUrl)
    {
        const string subject = "Verify your room252 email address";
        var textBody =
            $"Welcome to room252.\n\n"
            + $"Confirm your email address by visiting:\n{verifyUrl}\n\n"
            + "This link expires in 24 hours. If you did not create a room252 account, you can safely ignore this email.";

        var htmlBody = RenderEditorialHtml(
            kicker: "ACCOUNT VERIFICATION",
            headline: "Verify your email address",
            paragraphs:
            [
                "Thank you for joining room252. Please confirm your email address so your reader account is fully active and eligible for writing invitations."
            ],
            ctaLabel: "Verify email address",
            ctaUrl: verifyUrl,
            secondaryLabel: null,
            secondaryUrl: null,
            footerNote: "This verification link expires in 24 hours. If you did not create a room252 account, you can ignore this message.");

        return new EmailMessage(toEmail, subject, textBody, htmlBody);
    }

    public static EmailMessage BuildReaderResetPassword(string toEmail, string resetUrl)
    {
        const string subject = "Reset your room252 password";
        var textBody =
            $"We received a request to reset your room252 password.\n\n"
            + $"Choose a new password by visiting:\n{resetUrl}\n\n"
            + "This link expires in 30 minutes and can be used once. If you did not request this, you can safely ignore this email.";

        var htmlBody = RenderEditorialHtml(
            kicker: "PASSWORD RECOVERY",
            headline: "Reset your password",
            paragraphs:
            [
                "We received a request to reset the password for your room252 reader account.",
                "Use the button below to set a new password. Existing sessions will be signed out once your password is updated."
            ],
            ctaLabel: "Reset password",
            ctaUrl: resetUrl,
            secondaryLabel: null,
            secondaryUrl: null,
            footerNote: "This link expires in 30 minutes and can only be used once. If you did not request a reset, no changes have been made.");

        return new EmailMessage(toEmail, subject, textBody, htmlBody);
    }

    public static EmailMessage BuildAdminResetPassword(string toEmail, string resetUrl)
    {
        const string subject = "Reset your room252 staff desk password";
        var textBody =
            $"We received a request to reset your room252 Staff Desk password.\n\n"
            + $"Choose a new password by visiting:\n{resetUrl}\n\n"
            + "This link expires in 30 minutes and can be used once. If you did not request this, please notify an administrator.";

        var htmlBody = RenderEditorialHtml(
            kicker: "STAFF DESK SECURITY",
            headline: "Reset your staff desk password",
            paragraphs:
            [
                "We received a request to reset the password for your room252 Staff Desk account.",
                "Use the button below to set a new password. Active staff sessions will be revoked when the reset completes."
            ],
            ctaLabel: "Reset staff password",
            ctaUrl: resetUrl,
            secondaryLabel: null,
            secondaryUrl: null,
            footerNote: "This link expires in 30 minutes and can only be used once. If you did not request this reset, contact an administrator.");

        return new EmailMessage(toEmail, subject, textBody, htmlBody);
    }

    public static EmailMessage BuildNewsletterConfirm(
        string toEmail,
        string confirmUrl,
        string unsubscribeUrl)
    {
        const string subject = "Confirm your room252 newsletter subscription";
        var textBody =
            $"Thank you for subscribing to the room252 letter.\n\n"
            + $"Confirm your subscription by visiting:\n{confirmUrl}\n\n"
            + $"You can unsubscribe at any time:\n{unsubscribeUrl}";

        var htmlBody = RenderEditorialHtml(
            kicker: "THE ROOM252 LETTER",
            headline: "Confirm your subscription",
            paragraphs:
            [
                "You requested to receive dispatches and featured essays from room252.",
                "Please confirm your email address below to activate your subscription."
            ],
            ctaLabel: "Confirm subscription",
            ctaUrl: confirmUrl,
            secondaryLabel: "Unsubscribe at any time",
            secondaryUrl: unsubscribeUrl,
            footerNote: "If you did not sign up for the room252 newsletter, simply ignore this email and you will not be subscribed.");

        return new EmailMessage(toEmail, subject, textBody, htmlBody);
    }

    public static EmailMessage BuildPitchDeclined(string toEmail, IReadOnlyList<string> pitchTitles)
    {
        const string subject = "Update on your room252 pitch";
        var formattedTitles = pitchTitles.Count > 0
            ? string.Join(", ", pitchTitles.Select(title => $"\"{title}\""))
            : "your recent submission";

        var textBody =
            $"Thank you for pitching to room252 ({formattedTitles}). "
            + "After review, the editorial desk decided not to commission this pitch at this time.\n\n"
            + "We appreciate your interest in writing for room252 and welcome future pitches.";

        var htmlBody = RenderEditorialHtml(
            kicker: "EDITORIAL DESK",
            headline: "Update on your pitch",
            paragraphs:
            [
                $"Thank you for submitting {formattedTitles} to room252.",
                "After careful consideration, the editorial desk has decided not to commission this pitch at this time.",
                "We appreciate your time and encourage you to pitch again with future ideas."
            ],
            ctaLabel: null,
            ctaUrl: null,
            secondaryLabel: null,
            secondaryUrl: null,
            footerNote: "This note was sent by the room252 editorial desk.");

        return new EmailMessage(toEmail, subject, textBody, htmlBody);
    }

    private static string RenderEditorialHtml(
        string kicker,
        string headline,
        IReadOnlyList<string> paragraphs,
        string? ctaLabel,
        string? ctaUrl,
        string? secondaryLabel,
        string? secondaryUrl,
        string footerNote)
    {
        var safeCtaUrl = NormalizeHttpUrl(ctaUrl);
        var safeSecondaryUrl = NormalizeHttpUrl(secondaryUrl);

        var sb = new StringBuilder(2048);
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1.0\">");
        sb.Append($"<title>{WebUtility.HtmlEncode(headline)}</title></head>");
        sb.Append("<body style=\"margin:0;padding:0;background-color:#FAF8F5;color:#171615;font-family:Georgia,'Times New Roman',serif;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background-color:#FAF8F5;padding:32px 16px;\">");
        sb.Append("<tr><td align=\"center\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:580px;background-color:#FFFFFF;border:1px solid #E2DDD5;\">");

        // Masthead
        sb.Append("<tr><td style=\"padding:28px 32px 20px;border-bottom:1px solid #171615;\">");
        sb.Append("<div style=\"font-family:Georgia,'Times New Roman',serif;font-size:24px;letter-spacing:0.06em;color:#171615;\">room252</div>");
        sb.Append($"<div style=\"margin-top:6px;font-family:Arial,Helvetica,sans-serif;font-size:11px;letter-spacing:0.16em;color:#6E6A63;\">{WebUtility.HtmlEncode(kicker)}</div>");
        sb.Append("</td></tr>");

        // Main Body
        sb.Append("<tr><td style=\"padding:32px;\">");
        sb.Append($"<h1 style=\"margin:0 0 18px;font-family:Georgia,'Times New Roman',serif;font-size:26px;font-weight:400;line-height:1.25;color:#171615;\">{WebUtility.HtmlEncode(headline)}</h1>");

        foreach (var paragraph in paragraphs)
        {
            sb.Append($"<p style=\"margin:0 0 14px;font-family:Arial,Helvetica,sans-serif;font-size:15px;line-height:1.65;color:#2E2C29;\">{WebUtility.HtmlEncode(paragraph)}</p>");
        }

        if (!string.IsNullOrWhiteSpace(ctaLabel) && safeCtaUrl is not null)
        {
            var encodedUrl = WebUtility.HtmlEncode(safeCtaUrl);
            sb.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:24px 0 20px;\"><tr><td>");
            sb.Append($"<a href=\"{encodedUrl}\" style=\"display:inline-block;padding:12px 24px;background-color:#171615;color:#FAF8F5;text-decoration:none;font-family:Arial,Helvetica,sans-serif;font-size:14px;letter-spacing:0.04em;\">{WebUtility.HtmlEncode(ctaLabel)}</a>");
            sb.Append("</td></tr></table>");
            sb.Append("<p style=\"margin:0 0 12px;font-family:Arial,Helvetica,sans-serif;font-size:12px;line-height:1.6;color:#6E6A63;word-break:break-all;\">");
            sb.Append("If the button does not open, copy and paste this link into your browser:<br>");
            sb.Append($"<a href=\"{encodedUrl}\" style=\"color:#171615;text-decoration:underline;\">{encodedUrl}</a>");
            sb.Append("</p>");
        }

        if (!string.IsNullOrWhiteSpace(secondaryLabel) && safeSecondaryUrl is not null)
        {
            var encodedSecondary = WebUtility.HtmlEncode(safeSecondaryUrl);
            sb.Append("<p style=\"margin:18px 0 0;padding-top:16px;border-top:1px solid #ECE7DF;font-family:Arial,Helvetica,sans-serif;font-size:12px;line-height:1.6;color:#6E6A63;\">");
            sb.Append($"<a href=\"{encodedSecondary}\" style=\"color:#6E6A63;text-decoration:underline;\">{WebUtility.HtmlEncode(secondaryLabel)}</a>");
            sb.Append("</p>");
        }

        sb.Append("</td></tr>");

        // Footer
        sb.Append("<tr><td style=\"padding:20px 32px;background-color:#FAF8F5;border-top:1px solid #E2DDD5;\">");
        sb.Append($"<p style=\"margin:0;font-family:Arial,Helvetica,sans-serif;font-size:12px;line-height:1.6;color:#6E6A63;\">{WebUtility.HtmlEncode(footerNote)}</p>");
        sb.Append("</td></tr>");

        sb.Append("</table></td></tr></table></body></html>");
        return sb.ToString();
    }

    private static string? NormalizeHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
        {
            return null;
        }

        return parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps
            ? trimmed
            : null;
    }
}
