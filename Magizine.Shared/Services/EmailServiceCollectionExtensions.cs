using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Magizine.Shared.Services;

/// <summary>
/// Registers <see cref="IEmailSender"/> and validated <see cref="EmailOptions"/> consistently
/// across API hosts.
/// </summary>
public static class EmailServiceCollectionExtensions
{
    public static IServiceCollection AddMagizineEmailSender(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string appName)
    {
        var section = configuration.GetSection(EmailOptions.SectionName);
        var options = section.Get<EmailOptions>() ?? new EmailOptions();
        options.Validate(appName, environment.IsDevelopment());

        services.Configure<EmailOptions>(section);

        var provider = options.ResolveEffectiveProvider(environment.IsDevelopment());
        if (provider == EmailOptions.ProviderSmtp)
        {
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else
        {
            services.AddSingleton<IEmailSender, DevLogEmailSender>();
        }

        return services;
    }
}
