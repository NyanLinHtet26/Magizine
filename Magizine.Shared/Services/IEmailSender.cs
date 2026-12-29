namespace Magizine.Shared.Services;

public sealed record EmailMessage(
    string To,
    string Subject,
    string TextBody);

/// <summary>
/// Outbound transactional email abstraction. Development uses <see cref="DevLogEmailSender"/>
/// (log-only, zero credentials); swap with an SMTP/provider implementation for production.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}
