using Microsoft.Extensions.Logging;

namespace Magizine.Shared.Services;

/// <summary>
/// Development-only <see cref="IEmailSender"/> that writes outbound messages and action links
/// to the application log so recovery, verification, and newsletter opt-in flows work locally
/// without external SMTP credentials or paid providers.
/// </summary>
public sealed class DevLogEmailSender : IEmailSender
{
    private readonly ILogger<DevLogEmailSender> _logger;

    public DevLogEmailSender(ILogger<DevLogEmailSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        _logger.LogInformation(
            "[DEV EMAIL] To: {To} | Subject: {Subject}{NewLine}{Body}",
            message.To,
            message.Subject,
            Environment.NewLine,
            message.TextBody);
        return Task.CompletedTask;
    }
}
