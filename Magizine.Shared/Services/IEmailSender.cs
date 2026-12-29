namespace Magizine.Shared.Services;

public sealed record EmailMessage(
    string To,
    string Subject,
    string TextBody,
    string? HtmlBody = null);

/// <summary>
/// Outbound transactional email abstraction. Uses <see cref="SmtpEmailSender"/> when
/// <c>Email:Provider</c> is <c>Smtp</c> and <see cref="DevLogEmailSender"/> for local/test
/// log-only mode.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
