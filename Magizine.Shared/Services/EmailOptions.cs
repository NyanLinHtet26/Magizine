using System.Net.Mail;

namespace Magizine.Shared.Services;

/// <summary>
/// Transactional email delivery settings, bound from the <c>Email</c> configuration section.
/// Non-secret defaults live in appsettings.json; <see cref="Username"/>, <see cref="Password"/>,
/// and <see cref="FromEmail"/> must be supplied via <c>dotnet user-secrets</c> or environment variables.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public const string ProviderSmtp = "Smtp";
    public const string ProviderDevLog = "DevLog";

    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 120;

    /// <summary>
    /// Delivery transport: <c>Smtp</c> for real transactional email or <c>DevLog</c> for local/test
    /// log-only mode. Non-Development environments must use <c>Smtp</c>.
    /// </summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>SMTP server hostname (default: <c>smtp.gmail.com</c>).</summary>
    public string SmtpHost { get; set; } = "smtp.gmail.com";

    /// <summary>SMTP server port (default: <c>587</c> for STARTTLS).</summary>
    public int SmtpPort { get; set; } = 587;

    /// <summary>Enables TLS/STARTTLS encryption when talking to the SMTP server.</summary>
    public bool EnableSsl { get; set; } = true;

    /// <summary>Sender email address shown in the From header.</summary>
    public string FromEmail { get; set; } = string.Empty;

    /// <summary>Sender display name shown in the From header.</summary>
    public string FromName { get; set; } = "room252";

    /// <summary>SMTP login username (for Gmail SMTP, the full Gmail address). Supplied via secrets.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>SMTP password or 16-character Gmail App Password. Supplied via secrets, never committed.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Network timeout in seconds for a single SMTP send attempt.</summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Resolves the canonical provider name (<see cref="ProviderSmtp"/> or <see cref="ProviderDevLog"/>).
    /// </summary>
    public string ResolveEffectiveProvider(bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(Provider))
        {
            return isDevelopment ? ProviderDevLog : string.Empty;
        }

        if (Provider.Equals(ProviderSmtp, StringComparison.OrdinalIgnoreCase))
        {
            return ProviderSmtp;
        }

        if (Provider.Equals(ProviderDevLog, StringComparison.OrdinalIgnoreCase))
        {
            return ProviderDevLog;
        }

        return Provider.Trim();
    }

    /// <summary>
    /// Validates email delivery settings at startup so misconfigured SMTP credentials or accidental
    /// log-only production deployments fail fast with actionable messages.
    /// </summary>
    public EmailOptions Validate(string appName, bool isDevelopment)
    {
        var problems = new List<string>();
        var effectiveProvider = ResolveEffectiveProvider(isDevelopment);

        if (string.IsNullOrEmpty(effectiveProvider))
        {
            problems.Add(
                $"'{SectionName}:Provider' must be set to '{ProviderSmtp}' outside Development.");
        }
        else if (effectiveProvider == ProviderDevLog)
        {
            if (!isDevelopment)
            {
                problems.Add(
                    $"'{SectionName}:Provider' cannot be '{ProviderDevLog}' outside Development; "
                    + $"configure '{ProviderSmtp}' for real email delivery.");
            }
        }
        else if (effectiveProvider != ProviderSmtp)
        {
            problems.Add(
                $"'{SectionName}:Provider' value '{effectiveProvider}' is unsupported. "
                + $"Use '{ProviderSmtp}' or '{ProviderDevLog}'.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(SmtpHost))
            {
                problems.Add($"'{SectionName}:SmtpHost' is required when using '{ProviderSmtp}'.");
            }

            if (SmtpPort is < MinPort or > MaxPort)
            {
                problems.Add(
                    $"'{SectionName}:SmtpPort' is {SmtpPort}; it must be between {MinPort} and {MaxPort}.");
            }

            if (TimeoutSeconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
            {
                problems.Add(
                    $"'{SectionName}:TimeoutSeconds' is {TimeoutSeconds}; it must be between {MinTimeoutSeconds} and {MaxTimeoutSeconds}.");
            }

            if (string.IsNullOrWhiteSpace(FromEmail) || !MailAddress.TryCreate(FromEmail.Trim(), out _))
            {
                problems.Add(
                    $"'{SectionName}:FromEmail' must be a valid email address. Set it with: "
                    + "dotnet user-secrets set \"Email:FromEmail\" \"<address>\" --project <path-to-csproj>");
            }

            if (string.IsNullOrWhiteSpace(Username))
            {
                problems.Add(
                    $"'{SectionName}:Username' is required for '{ProviderSmtp}'. Set it with: "
                    + "dotnet user-secrets set \"Email:Username\" \"<username>\" --project <path-to-csproj>");
            }

            if (string.IsNullOrWhiteSpace(Password))
            {
                problems.Add(
                    $"'{SectionName}:Password' is required for '{ProviderSmtp}'. Set it with: "
                    + "dotnet user-secrets set \"Email:Password\" \"<app-password>\" --project <path-to-csproj>");
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"{appName} cannot start with an invalid '{SectionName}' configuration:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem)));
        }

        return this;
    }
}
