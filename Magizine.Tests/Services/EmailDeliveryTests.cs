using FluentAssertions;
using Magizine.Shared.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Magizine.Tests.Services;

public sealed class EmailDeliveryTests
{
    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Magizine.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public void EmailOptions_Validate_AcceptsValidGmailSmtpConfigInProductionAndDevelopment()
    {
        var options = new EmailOptions
        {
            Provider = EmailOptions.ProviderSmtp,
            SmtpHost = "smtp.gmail.com",
            SmtpPort = 587,
            EnableSsl = true,
            FromEmail = "editor@example.com",
            FromName = "room252",
            Username = "editor@example.com",
            Password = "app-password-placeholder",
            TimeoutSeconds = 15
        };

        var actDev = () => options.Validate("MagizinePublic.Api", isDevelopment: true);
        var actProd = () => options.Validate("MagizinePublic.Api", isDevelopment: false);

        actDev.Should().NotThrow();
        actProd.Should().NotThrow();
    }

    [Fact]
    public void EmailOptions_Validate_FailsClosedInProductionForBlankOrDevLogProvider()
    {
        var blank = new EmailOptions { Provider = "" };
        var devLog = new EmailOptions { Provider = EmailOptions.ProviderDevLog };

        blank.Invoking(o => o.Validate("MagizinePublic.Api", isDevelopment: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*Email:Provider*Smtp*");

        devLog.Invoking(o => o.Validate("MagizinePublic.Api", isDevelopment: false))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*DevLog*outside Development*");
    }

    [Fact]
    public void EmailOptions_Validate_RejectsIncompleteSmtpConfiguration()
    {
        var broken = new EmailOptions
        {
            Provider = EmailOptions.ProviderSmtp,
            SmtpHost = "",
            SmtpPort = 0,
            FromEmail = "not-an-email",
            Username = "",
            Password = "",
            TimeoutSeconds = 0
        };

        broken.Invoking(o => o.Validate("MagizineAdmin.Api", isDevelopment: true))
            .Should().Throw<InvalidOperationException>()
            .WithMessage("*SmtpHost*")
            .WithMessage("*SmtpPort*")
            .WithMessage("*FromEmail*")
            .WithMessage("*Username*")
            .WithMessage("*Password*")
            .WithMessage("*TimeoutSeconds*");
    }

    [Fact]
    public void AddMagizineEmailSender_ResolvesSmtpOrDevLogBasedOnConfiguration()
    {
        var smtpConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Provider"] = "Smtp",
                ["Email:SmtpHost"] = "smtp.gmail.com",
                ["Email:SmtpPort"] = "587",
                ["Email:EnableSsl"] = "true",
                ["Email:FromEmail"] = "desk@example.com",
                ["Email:FromName"] = "room252",
                ["Email:Username"] = "desk@example.com",
                ["Email:Password"] = "secret-token",
                ["Email:TimeoutSeconds"] = "15"
            })
            .Build();

        var smtpServices = new ServiceCollection();
        smtpServices.AddLogging();
        smtpServices.AddMagizineEmailSender(smtpConfig, new StubHostEnvironment(Environments.Production), "MagizinePublic.Api");
        using var smtpProvider = smtpServices.BuildServiceProvider();
        smtpProvider.GetRequiredService<IEmailSender>().Should().BeOfType<SmtpEmailSender>();

        var devConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:Provider"] = "DevLog"
            })
            .Build();

        var devServices = new ServiceCollection();
        devServices.AddLogging();
        devServices.AddMagizineEmailSender(devConfig, new StubHostEnvironment(Environments.Development), "MagizinePublic.Api");
        using var devProvider = devServices.BuildServiceProvider();
        devProvider.GetRequiredService<IEmailSender>().Should().BeOfType<DevLogEmailSender>();
    }

    [Fact]
    public void EditorialEmailTemplateBuilder_BuildsHtmlAndTextForAllFiveTemplates()
    {
        var verify = EditorialEmailTemplateBuilder.BuildVerifyEmail(
            "reader@example.com",
            "http://localhost:3000/reader/verify-email?token=abc123");
        verify.TextBody.Should().Contain("verify-email?token=abc123");
        verify.HtmlBody.Should().NotBeNullOrWhiteSpace()
            .And.Contain("room252")
            .And.Contain("verify-email?token=abc123");

        var readerReset = EditorialEmailTemplateBuilder.BuildReaderResetPassword(
            "reader@example.com",
            "http://localhost:3000/reader/reset-password?token=r1");
        readerReset.TextBody.Should().Contain("reset-password?token=r1");
        readerReset.HtmlBody.Should().Contain("reset-password?token=r1");

        var adminReset = EditorialEmailTemplateBuilder.BuildAdminResetPassword(
            "admin@example.com",
            "http://localhost:3001/admin/reset-password?token=a1");
        adminReset.TextBody.Should().Contain("admin/reset-password?token=a1");
        adminReset.HtmlBody.Should().Contain("admin/reset-password?token=a1");

        var newsletter = EditorialEmailTemplateBuilder.BuildNewsletterConfirm(
            "sub@example.com",
            "http://localhost:3000/newsletter/confirm?token=c1",
            "http://localhost:3000/newsletter/unsubscribe?token=u1");
        newsletter.TextBody.Should().Contain("confirm?token=c1").And.Contain("unsubscribe?token=u1");
        newsletter.HtmlBody.Should().Contain("confirm?token=c1").And.Contain("unsubscribe?token=u1");

        var declined = EditorialEmailTemplateBuilder.BuildPitchDeclined(
            "writer@example.com",
            ["<script>alert('xss')</script> & Coffee"]);
        declined.TextBody.Should().Contain("Coffee");
        declined.HtmlBody.Should().NotBeNullOrWhiteSpace()
            .And.NotContain("<script>")
            .And.Contain("&lt;script&gt;")
            .And.Contain("&amp; Coffee");
    }

    [Fact]
    public void EditorialEmailTemplateBuilder_StripsNonHttpActionUrlsFromHtmlHref()
    {
        var msg = EditorialEmailTemplateBuilder.BuildVerifyEmail(
            "reader@example.com",
            "javascript:alert(1)");

        msg.HtmlBody.Should().NotBeNullOrWhiteSpace()
            .And.NotContain("href=\"javascript:");
    }
}
