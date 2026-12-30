using FluentAssertions;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Magizine.Tests.Services;

public sealed class CentralConfigurationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"magizine-config-tests-{Guid.NewGuid():N}");

    public CentralConfigurationTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void FindConfigFolderPath_PrioritizesConfiguredConfigDirOverParentWalk()
    {
        var siteDir = Path.Combine(_tempRoot, "Sites", "Magizine", "PublicApi");
        var parentConfigDir = Path.Combine(_tempRoot, "Sites", "Magizine", "Config");
        var explicitConfigDir = Path.Combine(_tempRoot, "ExternalData", "Config");

        Directory.CreateDirectory(siteDir);
        Directory.CreateDirectory(parentConfigDir);
        Directory.CreateDirectory(explicitConfigDir);

        File.WriteAllText(Path.Combine(parentConfigDir, "appsettings.json"), """{ "Stage": "dev" }""");
        File.WriteAllText(Path.Combine(explicitConfigDir, "appsettings.json"), """{ "Stage": "netbird" }""");

        var resolved = ConfigurationExtension.FindConfigFolderPath(
            contentRootPath: siteDir,
            configuredConfigDir: explicitConfigDir);

        resolved.Should().Be(Path.GetFullPath(explicitConfigDir));
    }

    [Fact]
    public void FindConfigFolderPath_WalksParentDirectoriesForIisAndRepoLayouts()
    {
        var siteDir = Path.Combine(_tempRoot, "Sites", "Magizine", "AdminApi");
        var sharedConfigDir = Path.Combine(_tempRoot, "Sites", "Magizine", "Config");

        Directory.CreateDirectory(siteDir);
        Directory.CreateDirectory(sharedConfigDir);
        File.WriteAllText(Path.Combine(sharedConfigDir, "appsettings.json"), """{ "Stage": "netbird" }""");

        var resolved = ConfigurationExtension.FindConfigFolderPath(contentRootPath: siteDir);

        resolved.Should().Be(Path.GetFullPath(sharedConfigDir));
    }

    [Fact]
    public void FindConfigFolderPath_ThrowsClearErrorWhenConfiguredDirIsMissingBaseFile()
    {
        var emptyDir = Path.Combine(_tempRoot, "MissingBase");
        Directory.CreateDirectory(emptyDir);

        var act = () => ConfigurationExtension.FindConfigFolderPath(
            contentRootPath: _tempRoot,
            configuredConfigDir: emptyDir);

        act.Should().Throw<DirectoryNotFoundException>()
            .WithMessage("*MAGIZINE_CONFIG_DIR*appsettings.json*");
    }

    [Fact]
    public void ResolveStage_UsesBaseFileStageAndSupportsOverrideAndRejectsPathTraversal()
    {
        var configDir = CreateTempConfigDir(stage: "dev");
        File.WriteAllText(Path.Combine(configDir, "magizine-setting-dev.json"), "{}");
        File.WriteAllText(Path.Combine(configDir, "magizine-setting-netbird.json"), "{}");

        ConfigurationExtension.ResolveStage(configDir).Should().Be("dev");
        ConfigurationExtension.ResolveStage(configDir, stageOverride: "NETBIRD").Should().Be("netbird");

        var invalidAct = () => ConfigurationExtension.ResolveStage(configDir, stageOverride: "../prod");
        invalidAct.Should().Throw<InvalidOperationException>()
            .WithMessage("*Invalid stage name*");

        var missingAct = () => ConfigurationExtension.ResolveStage(configDir, stageOverride: "staging");
        missingAct.Should().Throw<FileNotFoundException>()
            .WithMessage("*magizine-setting-staging.json*");
    }

    [Fact]
    public void AddMagizineStageConfig_IsolatesPublicAndAdminSectionsAndFlattensOwnKeys()
    {
        var configDir = CreateTempConfigDir(stage: "netbird");
        File.WriteAllText(
            Path.Combine(configDir, "magizine-setting-netbird.json"),
            """
            {
              "AppUrls": {
                "PublicBaseUrl": "http://100.64.0.10:3000",
                "AdminBaseUrl": "http://100.64.0.10:3001"
              },
              "PublicApi": {
                "Cors": { "AllowedOrigins": [ "http://100.64.0.10:3000" ] },
                "Jwt": { "Issuer": "Magizine.Public", "Audience": "Magizine.Public.Client", "AccessTokenExpiryMinutes": 15 }
              },
              "AdminApi": {
                "Cors": { "AllowedOrigins": [ "http://100.64.0.10:3001" ] },
                "Jwt": { "Issuer": "Magizine.Admin", "Audience": "Magizine.Admin.Client", "AccessTokenExpiryMinutes": 15 }
              }
            }
            """);
        File.WriteAllText(
            Path.Combine(configDir, "magizine-setting-netbird.local.json"),
            """
            {
              "ConnectionStrings": { "DefaultConnection": "Server=SQL01;Database=MagizineDB;" },
              "PublicApi": { "Jwt": { "Key": "public-signing-key-with-at-least-32-bytes!!" } },
              "AdminApi": { "Jwt": { "Key": "admin-signing-key-with-at-least-32-bytes!!!" } }
            }
            """);

        var publicConfig = BuildIsolatedConfig(configDir, ConfigurationExtension.PublicApiSection);
        var adminConfig = BuildIsolatedConfig(configDir, ConfigurationExtension.AdminApiSection);

        publicConfig["Jwt:Issuer"].Should().Be("Magizine.Public");
        publicConfig["Jwt:Key"].Should().Be("public-signing-key-with-at-least-32-bytes!!");
        publicConfig["Cors:AllowedOrigins:0"].Should().Be("http://100.64.0.10:3000");
        publicConfig["ConnectionStrings:DefaultConnection"].Should().Be("Server=SQL01;Database=MagizineDB;");
        publicConfig["AdminApi:Jwt:Key"].Should().BeNull();
        publicConfig.AsEnumerable().Select(kv => kv.Key)
            .Should().NotContain(k => k.StartsWith("AdminApi", StringComparison.OrdinalIgnoreCase));

        adminConfig["Jwt:Issuer"].Should().Be("Magizine.Admin");
        adminConfig["Jwt:Key"].Should().Be("admin-signing-key-with-at-least-32-bytes!!!");
        adminConfig["Cors:AllowedOrigins:0"].Should().Be("http://100.64.0.10:3001");
        adminConfig["PublicApi:Jwt:Key"].Should().BeNull();
        adminConfig.AsEnumerable().Select(kv => kv.Key)
            .Should().NotContain(k => k.StartsWith("PublicApi", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddMagizineStageConfig_RejectsIdenticalJwtKeyAcrossPublicAndAdminApis()
    {
        var configDir = CreateTempConfigDir(stage: "netbird");
        File.WriteAllText(Path.Combine(configDir, "magizine-setting-netbird.json"), "{}");
        File.WriteAllText(
            Path.Combine(configDir, "magizine-setting-netbird.local.json"),
            """
            {
              "PublicApi": { "Jwt": { "Key": "shared-dangerous-key-must-be-rejected-at-startup!" } },
              "AdminApi": { "Jwt": { "Key": "shared-dangerous-key-must-be-rejected-at-startup!" } }
            }
            """);

        var act = () => BuildIsolatedConfig(configDir, ConfigurationExtension.PublicApiSection);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Jwt:Key*PublicApi*AdminApi*");
    }

    [Fact]
    public void AddMagizineStageConfig_PreservesStrictPrecedenceBeforeSecretsAndTestOverrides()
    {
        var configDir = CreateTempConfigDir(stage: "dev");
        File.WriteAllText(
            Path.Combine(configDir, "magizine-setting-dev.json"),
            """
            {
              "Email": { "Provider": "DevLog", "SmtpHost": "stage-host", "FromName": "stage-name" },
              "PublicApi": {
                "Jwt": { "Issuer": "Magizine.Public", "Key": "stage-key-123456789012345678901234567890" }
              }
            }
            """);
        File.WriteAllText(
            Path.Combine(configDir, "magizine-setting-dev.local.json"),
            """
            {
              "Email": { "Provider": "Smtp", "SmtpHost": "local-host" },
              "PublicApi": {
                "Jwt": { "Key": "local-key-123456789012345678901234567890" }
              }
            }
            """);

        var fakeSecretsFile = Path.Combine(_tempRoot, "secrets.json");
        File.WriteAllText(
            fakeSecretsFile,
            """
            {
              "Email": { "SmtpHost": "user-secrets-host" },
              "Jwt": { "Key": "user-secrets-key-123456789012345678901234" }
            }
            """);

        var builder = new ConfigurationBuilder();
        builder.AddJsonFile(fakeSecretsFile, optional: false, reloadOnChange: false);
        builder.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Provider"] = "DevLog"
        });

        // Must insert BEFORE secrets.json and the subsequent in-memory test override.
        builder.AddMagizineStageConfig(
            contentRootPath: _tempRoot,
            apiSectionName: ConfigurationExtension.PublicApiSection,
            configuredConfigDir: configDir,
            stageOverride: null,
            reloadOnChange: false);

        var config = builder.Build();

        // From stage file (not overridden by local/secrets/test)
        config["Email:FromName"].Should().Be("stage-name");
        config["Jwt:Issuer"].Should().Be("Magizine.Public");

        // Local file overrides stage, and secrets.json overrides local file
        config["Email:SmtpHost"].Should().Be("user-secrets-host");
        config["Jwt:Key"].Should().Be("user-secrets-key-123456789012345678901234");

        // Post-secrets in-memory test override beats everything
        config["Email:Provider"].Should().Be("DevLog");
    }

    [Theory]
    [InlineData("dev", ConfigurationExtension.PublicApiSection, "Magizine.Public", "Magizine.Public.Client", "DevLog", "", false)]
    [InlineData("dev", ConfigurationExtension.AdminApiSection, "Magizine.Admin", "Magizine.Admin.Client", "DevLog", "", false)]
    [InlineData("netbird", ConfigurationExtension.PublicApiSection, "Magizine.Public", "Magizine.Public.Client", "Smtp", @"C:\MagizineData\SharedUploads", false)]
    [InlineData("netbird", ConfigurationExtension.AdminApiSection, "Magizine.Admin", "Magizine.Admin.Client", "Smtp", @"C:\MagizineData\SharedUploads", false)]
    [InlineData("prod", ConfigurationExtension.PublicApiSection, "Magizine.Public", "Magizine.Public.Client", "Smtp", @"C:\MagizineData\SharedUploads", true)]
    [InlineData("prod", ConfigurationExtension.AdminApiSection, "Magizine.Admin", "Magizine.Admin.Client", "Smtp", @"C:\MagizineData\SharedUploads", true)]
    public void RepositoryConfigFolder_LoadsAllStagesSafelyWithZeroCommittedSecrets(
        string stage,
        string apiSection,
        string expectedIssuer,
        string expectedAudience,
        string expectedEmailProvider,
        string expectedUploadPath,
        bool expectedRequireHttps)
    {
        var repoConfigDir = ConfigurationExtension.FindConfigFolderPath(AppContext.BaseDirectory);

        var builder = new ConfigurationBuilder();
        builder.AddMagizineStageConfig(
            contentRootPath: AppContext.BaseDirectory,
            apiSectionName: apiSection,
            configuredConfigDir: repoConfigDir,
            stageOverride: stage,
            reloadOnChange: false);

        var config = builder.Build();

        config["Jwt:Issuer"].Should().Be(expectedIssuer);
        config["Jwt:Audience"].Should().Be(expectedAudience);
        config.GetValue<int>("Jwt:AccessTokenExpiryMinutes").Should().Be(15);
        config["Email:Provider"].Should().Be(expectedEmailProvider);
        config["FileStorage:UploadPath"].Should().Be(expectedUploadPath);

        var authCookies = config.GetSection(AuthCookieOptions.SectionName).Get<AuthCookieOptions>()
            ?? new AuthCookieOptions();
        authCookies.RequireHttps.Should().Be(expectedRequireHttps);

        // Tracked stage files must never ship hardcoded signing keys or SMTP passwords.
        // (Only assert when no untracked local override exists in the workspace Config/ folder.)
        if (!File.Exists(ConfigurationExtension.GetLocalStageFilePath(repoConfigDir, stage)))
        {
            config["Jwt:Key"].Should().BeNullOrEmpty();
            config["Email:Password"].Should().BeNullOrEmpty();
        }

        var cors = config.GetSection(CorsOptions.SectionName).Get<CorsOptions>() ?? new CorsOptions();
        cors.Invoking(c => c.Validate(apiSection)).Should().NotThrow();
    }

    [Theory]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, true)]
    public void AuthCookieOptions_ResolveSecureFlag_EnforcesFailClosedProductionAndAllowsNetBirdHttp(
        bool isDevelopment,
        bool isHttps,
        bool requireHttps,
        bool expectedSecure)
    {
        var defaults = new AuthCookieOptions();
        defaults.RequireHttps.Should().BeTrue();

        var options = new AuthCookieOptions { RequireHttps = requireHttps };
        options.ResolveSecureFlag(isDevelopment, isHttps).Should().Be(expectedSecure);
    }

    private string CreateTempConfigDir(string stage)
    {
        var configDir = Path.Combine(_tempRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(
            Path.Combine(configDir, "appsettings.json"),
            $$"""
            {
              "Stage": "{{stage}}",
              "AllowedHosts": "*"
            }
            """);
        return configDir;
    }

    private IConfigurationRoot BuildIsolatedConfig(string configDir, string apiSectionName)
    {
        var builder = new ConfigurationBuilder();
        builder.AddMagizineStageConfig(
            contentRootPath: _tempRoot,
            apiSectionName: apiSectionName,
            configuredConfigDir: configDir,
            stageOverride: null,
            reloadOnChange: false);
        return builder.Build();
    }
}
