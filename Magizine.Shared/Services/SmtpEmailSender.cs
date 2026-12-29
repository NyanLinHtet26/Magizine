using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Magizine.Shared.Services;

/// <summary>
/// Real transactional <see cref="IEmailSender"/> backed by .NET's built-in <see cref="SmtpClient"/>
/// (STARTTLS / SSL — compatible with Gmail App Passwords, Brevo, Outlook, Mailtrap, and AWS SES).
/// Creates a short-lived <see cref="SmtpClient"/> per send so concurrent requests remain thread-safe.
/// </summary>
public sealed class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message.To))
        {
            throw new ArgumentException("Recipient email address is required.", nameof(message));
        }

        using var mail = new MailMessage
        {
            From = string.IsNullOrWhiteSpace(_options.FromName)
                ? new MailAddress(_options.FromEmail.Trim())
                : new MailAddress(_options.FromEmail.Trim(), _options.FromName.Trim(), Encoding.UTF8),
            Subject = message.Subject,
            SubjectEncoding = Encoding.UTF8,
            Body = message.TextBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false
        };

        mail.To.Add(new MailAddress(message.To.Trim()));

        if (!string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            mail.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(
                    message.TextBody,
                    Encoding.UTF8,
                    MediaTypeNames.Text.Plain));
            mail.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(
                    message.HtmlBody,
                    Encoding.UTF8,
                    MediaTypeNames.Text.Html));
        }

        using var client = new SmtpClient(_options.SmtpHost.Trim(), _options.SmtpPort)
        {
            EnableSsl = _options.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Timeout = _options.TimeoutSeconds * 1000
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.Credentials = new NetworkCredential(_options.Username.Trim(), _options.Password);
        }

        await client.SendMailAsync(mail, ct);

        _logger.LogInformation(
            "Sent transactional email via SMTP ({Host}:{Port}) to {Recipient} | Subject: {Subject}",
            _options.SmtpHost,
            _options.SmtpPort,
            message.To.Trim(),
            message.Subject);
    }
}
