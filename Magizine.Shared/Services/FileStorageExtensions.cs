using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace Magizine.Shared.Services;

/// <summary>
/// DI registration and static file middleware helpers for shared media storage across
/// MagizineAdmin.Api and MagizinePublic.Api.
/// </summary>
public static class FileStorageExtensions
{
    /// <summary>
    /// Maximum multipart form body size (60 MB) to support uploading a cover photo + up to 10 gallery photos.
    /// </summary>
    public const long MaxMultipartRequestSizeBytes = 60L * 1024 * 1024;

    public static IServiceCollection AddMagizineFileStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<FileStorageOptions>(
            configuration.GetSection(FileStorageOptions.SectionName));

        services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = MaxMultipartRequestSizeBytes;
        });

        services.AddSingleton<IFileStorageService, LocalFileStorageService>();
        services.AddSingleton<IStoryHtmlSanitizer, StoryHtmlSanitizer>();
        return services;
    }

    /// <summary>
    /// Serves uploaded media files from the shared upload root at "/uploads" with strict
    /// image-only MIME allowlisting, <c>X-Content-Type-Options: nosniff</c>, and immutable
    /// 1-year browser/CDN caching headers (safe because every file has a unique ULID name).
    /// </summary>
    public static WebApplication UseMagizineStaticFiles(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value;
        var uploadRoot = options.ResolveUploadRootPath(app.Environment.ContentRootPath);

        var contentTypeProvider = new FileExtensionContentTypeProvider(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".jpg"] = "image/jpeg",
                [".jpeg"] = "image/jpeg",
                [".png"] = "image/png",
                [".webp"] = "image/webp"
            });

        var fileProvider = new PhysicalFileProvider(uploadRoot);
        app.Lifetime.ApplicationStopping.Register(fileProvider.Dispose);

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = fileProvider,
            RequestPath = options.RequestPath,
            ContentTypeProvider = contentTypeProvider,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
                ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            }
        });

        return app;
    }
}
