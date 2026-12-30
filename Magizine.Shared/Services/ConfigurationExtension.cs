using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Primitives;

namespace Magizine.Shared.Services;

/// <summary>
/// Loads centralized stage-based configuration (<c>Config/appsettings.json</c>,
/// <c>Config/magizine-setting-{stage}.json</c>, and optional git-ignored
/// <c>Config/magizine-setting-{stage}.local.json</c>) for both <c>MagizinePublic.Api</c>
/// and <c>MagizineAdmin.Api</c>.
/// </summary>
/// <remarks>
/// <para>
/// Precedence is strictly preserved (lowest to highest):
/// project <c>appsettings*.json</c> &lt; central <c>Config/</c> stage + <c>.local.json</c>
/// (with isolated per-API flattening) &lt; <c>dotnet user-secrets</c> &lt; OS/IIS Environment
/// Variables &lt; CLI args &lt; <c>WebApplicationFactory</c> test overrides.
/// </para>
/// <para>
/// Security isolation: only the calling API's section (<c>PublicApi</c> or <c>AdminApi</c>) is
/// projected into root configuration keys (<c>Jwt:*</c>, <c>Cors:*</c>); the sibling API's
/// section and signing secret are excluded from this process's <see cref="IConfiguration"/>.
/// </para>
/// </remarks>
public static partial class ConfigurationExtension
{
    public const string PublicApiSection = "PublicApi";
    public const string AdminApiSection = "AdminApi";

    public const string ConfigDirEnvVar = "MAGIZINE_CONFIG_DIR";
    public const string StageEnvVar = "MAGIZINE_STAGE";

    internal const string DefaultConfigFolderName = "Config";
    internal const string BaseSettingsFileName = "appsettings.json";

    private static readonly string[] KnownApiSections = [PublicApiSection, AdminApiSection];

    [GeneratedRegex("^[a-zA-Z0-9-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex StageNameRegex();

    /// <summary>
    /// Registers the centralized stage configuration source for the calling API host.
    /// Call immediately after <c>WebApplication.CreateBuilder(args)</c> and before
    /// <c>builder.AddModularService()</c>.
    /// </summary>
    public static WebApplicationBuilder AddMagizineStageConfig(
        this WebApplicationBuilder builder,
        string apiSectionName)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Configuration.AddMagizineStageConfig(
            contentRootPath: builder.Environment.ContentRootPath,
            apiSectionName: apiSectionName,
            configuredConfigDir: Environment.GetEnvironmentVariable(ConfigDirEnvVar),
            stageOverride: Environment.GetEnvironmentVariable(StageEnvVar));

        return builder;
    }

    /// <summary>
    /// Low-level overload that inserts the centralized stage configuration source into
    /// <paramref name="configurationBuilder"/> before <c>secrets.json</c>, environment variables,
    /// and command-line arguments. Accepts explicit directory and stage overrides for isolated unit tests.
    /// </summary>
    public static void AddMagizineStageConfig(
        this IConfigurationBuilder configurationBuilder,
        string contentRootPath,
        string apiSectionName,
        string? configuredConfigDir = null,
        string? stageOverride = null,
        bool reloadOnChange = true)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        var canonicalApiSection = NormalizeApiSectionName(apiSectionName);
        var configFolderPath = FindConfigFolderPath(
            contentRootPath,
            configuredConfigDir,
            AppContext.BaseDirectory);
        var stage = ResolveStage(configFolderPath, stageOverride);

        var source = new MagizineStageConfigurationSource(
            configFolderPath,
            stage,
            canonicalApiSection,
            reloadOnChange);

        var insertIndex = FindInsertionIndex(configurationBuilder.Sources);
        configurationBuilder.Sources.Insert(insertIndex, source);
    }

    /// <summary>
    /// Locates the central <c>Config</c> directory containing <c>appsettings.json</c>.
    /// Checks <paramref name="configuredConfigDir"/> (<c>MAGIZINE_CONFIG_DIR</c>) first, then
    /// walks up parent directories from <paramref name="contentRootPath"/> (and optionally
    /// <paramref name="fallbackBaseDirectory"/>).
    /// </summary>
    public static string FindConfigFolderPath(
        string contentRootPath,
        string? configuredConfigDir = null,
        string? fallbackBaseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredConfigDir))
        {
            var explicitDir = Path.GetFullPath(configuredConfigDir.Trim());
            var explicitBaseFile = Path.Combine(explicitDir, BaseSettingsFileName);
            if (!Directory.Exists(explicitDir) || !File.Exists(explicitBaseFile))
            {
                throw new DirectoryNotFoundException(
                    $"'{ConfigDirEnvVar}' points to '{explicitDir}', but '{BaseSettingsFileName}' was not found there.");
            }

            return explicitDir;
        }

        if (TryWalkParentsForConfigFolder(contentRootPath, out var foundFromContentRoot))
        {
            return foundFromContentRoot;
        }

        if (!string.IsNullOrWhiteSpace(fallbackBaseDirectory)
            && TryWalkParentsForConfigFolder(fallbackBaseDirectory, out var foundFromBase))
        {
            return foundFromBase;
        }

        throw new DirectoryNotFoundException(
            $"Central '{DefaultConfigFolderName}/{BaseSettingsFileName}' folder could not be found starting from "
            + $"'{contentRootPath}'. Place a shared '{DefaultConfigFolderName}' folder alongside the API directories "
            + $"or set the '{ConfigDirEnvVar}' environment variable (for example C:\\MagizineData\\Config).");
    }

    /// <summary>
    /// Resolves and validates the active stage (<c>dev</c>, <c>netbird</c>, <c>prod</c>, etc.)
    /// from <paramref name="stageOverride"/> (<c>MAGIZINE_STAGE</c>) or <c>Config/appsettings.json</c>.
    /// </summary>
    public static string ResolveStage(string configFolderPath, string? stageOverride = null)
    {
        if (string.IsNullOrWhiteSpace(configFolderPath))
        {
            throw new ArgumentException("Config folder path must not be empty.", nameof(configFolderPath));
        }

        var rawStage = !string.IsNullOrWhiteSpace(stageOverride)
            ? stageOverride.Trim()
            : ReadStageFromBaseFile(configFolderPath);

        if (string.IsNullOrWhiteSpace(rawStage))
        {
            throw new InvalidOperationException(
                $"Stage is not configured. Set '\"Stage\"' in '{Path.Combine(configFolderPath, BaseSettingsFileName)}' "
                + $"or set the '{StageEnvVar}' environment variable (for example 'dev', 'netbird', or 'prod').");
        }

        if (!StageNameRegex().IsMatch(rawStage))
        {
            throw new InvalidOperationException(
                $"Invalid stage name '{rawStage}'. Stage names may contain only ASCII letters, digits, and hyphens.");
        }

        var normalizedStage = rawStage.ToLowerInvariant();
        var stageFilePath = GetStageFilePath(configFolderPath, normalizedStage);
        if (!File.Exists(stageFilePath))
        {
            throw new FileNotFoundException(
                $"Stage configuration file '{stageFilePath}' was not found for stage '{normalizedStage}'.",
                stageFilePath);
        }

        return normalizedStage;
    }

    public static string GetStageFilePath(string configFolderPath, string normalizedStage)
        => Path.Combine(configFolderPath, $"magizine-setting-{normalizedStage}.json");

    public static string GetLocalStageFilePath(string configFolderPath, string normalizedStage)
        => Path.Combine(configFolderPath, $"magizine-setting-{normalizedStage}.local.json");

    private static string NormalizeApiSectionName(string apiSectionName)
    {
        if (string.IsNullOrWhiteSpace(apiSectionName))
        {
            throw new ArgumentException("API section name must not be empty.", nameof(apiSectionName));
        }

        foreach (var known in KnownApiSections)
        {
            if (string.Equals(apiSectionName.Trim(), known, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }

        throw new ArgumentException(
            $"Unsupported API section '{apiSectionName}'. Expected '{PublicApiSection}' or '{AdminApiSection}'.",
            nameof(apiSectionName));
    }

    private static bool TryWalkParentsForConfigFolder(string startPath, out string configFolderPath)
    {
        configFolderPath = string.Empty;

        if (string.IsNullOrWhiteSpace(startPath))
        {
            return false;
        }

        var current = new DirectoryInfo(Path.GetFullPath(startPath));
        while (current is not null)
        {
            var candidateDir = Path.Combine(current.FullName, DefaultConfigFolderName);
            var candidateBaseFile = Path.Combine(candidateDir, BaseSettingsFileName);
            if (Directory.Exists(candidateDir) && File.Exists(candidateBaseFile))
            {
                configFolderPath = candidateDir;
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    private static string? ReadStageFromBaseFile(string configFolderPath)
    {
        var baseFilePath = Path.Combine(configFolderPath, BaseSettingsFileName);
        if (!File.Exists(baseFilePath))
        {
            throw new FileNotFoundException(
                $"Central base configuration file '{baseFilePath}' was not found.",
                baseFilePath);
        }

        var baseConfig = new ConfigurationBuilder()
            .AddJsonFile(baseFilePath, optional: false, reloadOnChange: false)
            .Build();

        try
        {
            return baseConfig["Stage"]?.Trim();
        }
        finally
        {
            (baseConfig as IDisposable)?.Dispose();
        }
    }

    private static int FindInsertionIndex(IList<IConfigurationSource> sources)
    {
        for (var i = 0; i < sources.Count; i++)
        {
            var source = sources[i];

            if (source is EnvironmentVariablesConfigurationSource
                || source is CommandLineConfigurationSource)
            {
                return i;
            }

            if (source is JsonConfigurationSource jsonSource
                && !string.IsNullOrWhiteSpace(jsonSource.Path)
                && jsonSource.Path.EndsWith("secrets.json", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return sources.Count;
    }

    private sealed class MagizineStageConfigurationSource(
        string configFolderPath,
        string normalizedStage,
        string apiSectionName,
        bool reloadOnChange) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder)
            => new MagizineStageConfigurationProvider(
                configFolderPath,
                normalizedStage,
                apiSectionName,
                reloadOnChange);
    }

    private sealed class MagizineStageConfigurationProvider : ConfigurationProvider, IDisposable
    {
        private readonly string _apiSectionName;
        private readonly IConfigurationRoot _innerRoot;
        private readonly IDisposable? _reloadRegistration;

        public MagizineStageConfigurationProvider(
            string configFolderPath,
            string normalizedStage,
            string apiSectionName,
            bool reloadOnChange)
        {
            _apiSectionName = apiSectionName;

            var baseFilePath = Path.Combine(configFolderPath, BaseSettingsFileName);
            var stageFilePath = GetStageFilePath(configFolderPath, normalizedStage);
            var localStageFilePath = GetLocalStageFilePath(configFolderPath, normalizedStage);

            _innerRoot = new ConfigurationBuilder()
                .AddJsonFile(baseFilePath, optional: false, reloadOnChange: reloadOnChange)
                .AddJsonFile(stageFilePath, optional: false, reloadOnChange: reloadOnChange)
                .AddJsonFile(localStageFilePath, optional: true, reloadOnChange: reloadOnChange)
                .Build();

            if (reloadOnChange)
            {
                _reloadRegistration = ChangeToken.OnChange(
                    () => _innerRoot.GetReloadToken(),
                    () =>
                    {
                        Load();
                        OnReload();
                    });
            }
        }

        public override void Load()
        {
            ValidateDistinctApiJwtKeys(_innerRoot);

            var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var ownPrefix = _apiSectionName + ":";

            // Pass 1: copy shared root settings while excluding all API-scoped subtrees
            // so sibling API secrets (e.g. AdminApi:Jwt:Key) never enter this process's IConfiguration.
            foreach (var (key, value) in _innerRoot.AsEnumerable())
            {
                if (value is null || IsCommentKey(key) || BelongsToAnyApiSection(key))
                {
                    continue;
                }

                data[key] = value;
            }

            // Pass 2: flatten ONLY the calling API's own section to root keys (Jwt:*, Cors:*, etc.).
            foreach (var (key, value) in _innerRoot.AsEnumerable())
            {
                if (value is null || !key.StartsWith(ownPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relativeKey = key[ownPrefix.Length..];
                if (string.IsNullOrEmpty(relativeKey) || IsCommentKey(relativeKey))
                {
                    continue;
                }

                data[relativeKey] = value;
            }

            Data = data;
        }

        public void Dispose()
        {
            _reloadRegistration?.Dispose();
            (_innerRoot as IDisposable)?.Dispose();
        }

        private static void ValidateDistinctApiJwtKeys(IConfigurationRoot root)
        {
            var publicJwtKey = root[$"{PublicApiSection}:Jwt:Key"]?.Trim();
            var adminJwtKey = root[$"{AdminApiSection}:Jwt:Key"]?.Trim();

            if (!string.IsNullOrEmpty(publicJwtKey)
                && !string.IsNullOrEmpty(adminJwtKey)
                && string.Equals(publicJwtKey, adminJwtKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Central configuration cannot reuse the same 'Jwt:Key' across '{PublicApiSection}' and '{AdminApiSection}'. "
                    + "Generate an independent signing key (>= 32 bytes) for each API.");
            }
        }

        private static bool BelongsToAnyApiSection(string key)
        {
            foreach (var section in KnownApiSections)
            {
                if (key.Equals(section, StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith(section + ":", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsCommentKey(string key)
            => key.Equals("//", StringComparison.Ordinal)
               || key.EndsWith("://", StringComparison.Ordinal);
    }
}
