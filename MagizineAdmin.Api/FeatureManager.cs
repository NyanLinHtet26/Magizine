using System.Diagnostics;
using System.Globalization;
using System.Threading.RateLimiting;
using Magizine.DataBase;
using Magizine.Shared.Enums;
using Magizine.Shared.Exceptions;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.Activity;
using MagizineAdmin.Api.Features.Ad;
using MagizineAdmin.Api.Features.ArticleCategory;
using MagizineAdmin.Api.Features.Auth;
using MagizineAdmin.Api.Features.Author;
using MagizineAdmin.Api.Features.Article;
using MagizineAdmin.Api.Features.Contact;
using MagizineAdmin.Api.Features.Dashboard;
using MagizineAdmin.Api.Features.Newsletter;
using MagizineAdmin.Api.Features.Notification;
using MagizineAdmin.Api.Features.RequestArticle;
using MagizineAdmin.Api.Features.Staff;
using MagizineAdmin.Api.Features.Trending;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;

namespace MagizineAdmin.Api;

/// <summary>
/// Composition root. Every service and cross-cutting concern is registered here from one chain, so
/// Program.cs stays a readable summary of the pipeline rather than a wall of registrations.
/// </summary>
/// <remarks>
/// Follows the reference project's <c>AddModularService</c> shape, with three deliberate
/// departures, each for a security reason:
/// <list type="bullet">
/// <item>The signing key is validated at startup instead of being read as
/// <c>?? string.Empty</c>. An empty key does not fail loudly - it produces tokens anyone can
/// forge.</item>
/// <item>CORS uses an explicit origin allowlist that is empty by default, not the reference's
/// <c>AllowAnyOrigin()</c>.</item>
/// <item>401 and 403 responses are written as the same <see cref="ErrorEnvelope"/> as every other
/// failure, instead of the framework's empty-bodied challenge.</item>
/// </list>
/// </remarks>
public static class FeatureManager
{
    /// <summary>Display name used in the OpenAPI document.</summary>
    private const string ApiTitle = "Magizine Admin API";

    /// <summary>
    /// Registers everything the API needs. Call once from Program.cs.
    /// </summary>
    public static WebApplicationBuilder AddModularService(this WebApplicationBuilder builder)
        => builder
            .AddDatabaseServices()
            .AddCorsServices()
            .AddJwtServices()
            .AddRateLimiterServices()
            .AddSecurityServices()
            .AddFeatureServices();

    private static WebApplicationBuilder AddDatabaseServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddMagizineDatabase(builder.Configuration);
        return builder;
    }

    /// <summary>
    /// Restricts which browser origins may call this API. With an empty allowlist this registers a
    /// policy that permits nothing, which is the correct default while there is no frontend.
    /// </summary>
    private static WebApplicationBuilder AddCorsServices(this WebApplicationBuilder builder)
    {
        var appName = typeof(FeatureManager).Assembly.GetName().Name!;

        var corsOptions = builder.Configuration.GetSection(CorsOptions.SectionName).Get<CorsOptions>()
            ?? new CorsOptions();

        // Throws on a wildcard or malformed entry, so a typo cannot quietly open the API to
        // every site on the internet.
        corsOptions.Validate(appName);

        builder.Services.AddSingleton(Options.Create(corsOptions));

        using var startupLoggerFactory = LoggerFactory.Create(logging => logging
            .AddConfiguration(builder.Configuration.GetSection("Logging"))
            .AddConsole());

        if (corsOptions.IsEmpty)
        {
            startupLoggerFactory
                .CreateLogger($"{appName}.Cors")
                .LogWarning(
                    "No '{Cors}:AllowedOrigins' configured, so browser calls from other origins are "
                    + "blocked. That is expected until a frontend exists; add origins to the {Section} "
                    + "config section when one does.",
                    CorsOptions.SectionName,
                    CorsOptions.SectionName);
        }

        builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        {
            if (corsOptions.IsEmpty)
            {
                // Deliberately add no origins: same-origin and non-browser callers still work.
                return;
            }

            policy
                .WithOrigins(DevelopmentCorsOrigins.Expand(
                    corsOptions.AllowedOrigins,
                    builder.Environment.IsDevelopment()))
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
                // Tight on purpose. A custom request header needs adding here, and the preflight
                // failure that results is a clear signal rather than a silent open door.
                .WithHeaders("Authorization", "Content-Type", "Accept")
                .AllowCredentials();
        }));

        return builder;
    }

    private static WebApplicationBuilder AddJwtServices(this WebApplicationBuilder builder)
    {
        var appName = typeof(FeatureManager).Assembly.GetName().Name!;

        // Bind and validate eagerly. JwtOptions.Validate throws with setup instructions if the
        // key is missing or too short, so a misconfigured deployment cannot start at all.
        var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
            ?? throw new InvalidOperationException(
                $"The '{JwtOptions.SectionName}' configuration section is missing from {appName}.");

        jwtOptions.Validate(appName);

        builder.Services.AddSingleton(Options.Create(jwtOptions));

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // Validation rules come from Shared so the Admin and Author APIs cannot diverge.
                options.TokenValidationParameters = jwtOptions.ToValidationParameters();

                // Keep raw RFC 7519 claim names, so a "role" claim arrives as "role" rather than
                // being silently rewritten to ClaimTypes.Role.
                options.MapInboundClaims = false;

                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var tokenType = context.Principal?.FindFirst(MagizineClaims.TokenType)?.Value;
                        if (!string.Equals(tokenType, MagizineClaims.AccessTokenType, StringComparison.Ordinal))
                        {
                            context.Fail("Invalid token purpose.");
                            return;
                        }

                        var adminId = context.Principal?.FindFirst(MagizineClaims.Subject)?.Value;
                        var sessionId = context.Principal?.FindFirst(MagizineClaims.SessionId)?.Value;
                        var role = context.Principal?.FindFirst(MagizineClaims.Role)?.Value;
                        if (string.IsNullOrEmpty(adminId) || string.IsNullOrEmpty(sessionId))
                        {
                            context.Fail("Missing admin session.");
                            return;
                        }

                        var db = context.HttpContext.RequestServices.GetRequiredService<MagizineDbContext>();
                        var admin = await db.TblAdmins.AsNoTracking()
                            .Where(item => item.AdminId == adminId && item.IsActive && item.RefreshTokenHash != null)
                            .Select(item => new { item.ActiveSessionId, item.Role })
                            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                        if (admin is null || admin.ActiveSessionId != sessionId || admin.Role != role)
                        {
                            context.Fail("Admin session is no longer valid.");
                        }
                    },

                    // HandleResponse is set on both, so the envelope is always the body. The
                    // framework's own challenge is an empty 401, which would break the one-shape
                    // contract clients rely on. Because we suppress it, WWW-Authenticate is
                    // re-added by hand in WriteAuthEnvelopeAsync - without that header a
                    // spec-compliant client has no way to know it should send a token at all.
                    OnChallenge = async context =>
                    {
                        if (context.AuthenticateFailure is { } failure)
                        {
                            // Resolve from RequestServices so we never log through a disposed startup factory.
                            var authLogger = context.HttpContext.RequestServices
                                .GetRequiredService<ILoggerFactory>()
                                .CreateLogger($"{appName}.Authentication");
                            // The reason matters server-side but must not reach the client.
                            authLogger.LogWarning(
                                failure,
                                "Bearer token rejected on {Method} {Path}",
                                context.HttpContext.Request.Method,
                                context.HttpContext.Request.Path);
                        }

                        context.HandleResponse();

                        await WriteAuthEnvelopeAsync(
                            context.HttpContext,
                            statusCode: StatusCodes.Status401Unauthorized,
                            respCode: JsonResource.Unauthorized,
                            respDesp: "Authentication is required to access this resource.",
                            challenge: true);
                    },

                    OnForbidden = context => WriteAuthEnvelopeAsync(
                        context.HttpContext,
                        statusCode: StatusCodes.Status403Forbidden,
                        respCode: JsonResource.Forbidden,
                        respDesp: "You do not have permission to perform this action.",
                        challenge: false)
                };
            });

        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(
                MagizineClaims.StaffPolicy,
                policy => policy.RequireRole(MagizineClaims.AdminRole, MagizineClaims.EditorRole));
            options.AddPolicy(
                MagizineClaims.AdminOnlyPolicy,
                policy => policy.RequireRole(MagizineClaims.AdminRole));
        });

        builder.Services.AddOpenApi(options => options.AddDocumentTransformer(
            (document, _, _) =>
            {
                document.Info ??= new OpenApiInfo();
                document.Info.Title = ApiTitle;
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Paste the AccessToken from sign-in. No 'Bearer ' prefix needed."
                };
                return Task.CompletedTask;
            }));

        return builder;
    }

    private static WebApplicationBuilder AddRateLimiterServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy("auth-strict", httpContext =>
            {
                var limit = httpContext.RequestServices
                    .GetRequiredService<IConfiguration>()
                    .GetValue("RateLimiting:AuthStrictPermitLimit", 10);

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limit),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.AddPolicy("auth-refresh", httpContext =>
            {
                var limit = httpContext.RequestServices
                    .GetRequiredService<IConfiguration>()
                    .GetValue("RateLimiting:AuthRefreshPermitLimit", 30);

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, limit),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    });
            });

            options.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfterSeconds = 60;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                }

                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.ContentType = "application/json";
                context.HttpContext.Response.Headers[HeaderNames.RetryAfter] =
                    retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

                var traceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
                await context.HttpContext.Response.WriteAsJsonAsync(
                    new ErrorEnvelope
                    {
                        RespType = EnumRespType.Error,
                        RespCode = JsonResource.TooManyRequests,
                        RespDesp = "Too many requests. Please wait a moment and try again.",
                        TraceId = traceId,
                        Errors = null
                    },
                    cancellationToken);
            };
        });

        return builder;
    }

    /// <summary>
    /// Registers the stateless singletons. No DbContext here: it is scoped per request, so a
    /// singleton holding one would be a threading bug.
    /// </summary>
    private static WebApplicationBuilder AddSecurityServices(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<AuthCookieOptions>(builder.Configuration.GetSection(AuthCookieOptions.SectionName));
        builder.Services.Configure<AppUrlOptions>(builder.Configuration.GetSection(AppUrlOptions.SectionName));
        builder.Services.AddMagizineEmailSender(builder.Configuration, builder.Environment, "MagizineAdmin.Api");
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PasswordHasher>();
        builder.Services.AddSingleton<JwtTokenGenerator>();
        return builder;
    }

    /// <summary>
    /// Replaces the framework's empty-bodied 401/403 with the shared error envelope, so a client
    /// parses one shape for every failed request.
    /// </summary>
    /// <param name="challenge">
    /// True for a 401, which adds <c>WWW-Authenticate: Bearer</c>. Required because the default
    /// challenge that would normally set that header was suppressed.
    /// </param>
    private static Task WriteAuthEnvelopeAsync(
        HttpContext httpContext,
        int statusCode,
        string respCode,
        string respDesp,
        bool challenge)
    {
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;
        httpContext.Response.ContentType = "application/json";

        if (challenge && !httpContext.Response.Headers.ContainsKey(HeaderNames.WWWAuthenticate))
        {
            httpContext.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        }

        return httpContext.Response.WriteAsJsonAsync(
            new ErrorEnvelope
            {
                RespType = EnumRespType.Error,
                RespCode = respCode,
                RespDesp = respDesp,
                TraceId = traceId,
                Errors = null
            },
            httpContext.RequestAborted);
    }

    /// <summary>
    /// Registers feature-specific services (controllers, services, etc.) for this API.
    /// Keeps the main chain clean and makes it easy to see what each API exposes.
    /// </summary>
    private static WebApplicationBuilder AddFeatureServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddMagizineFileStorage(builder.Configuration);
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<StaffActivityLogger>();
        builder.Services.AddScoped<ActivityService>();
        builder.Services.AddScoped<StaffService>();
        builder.Services.AddScoped<DashboardService>();
        builder.Services.AddScoped<NotificationService>();
        builder.Services.AddScoped<TrendingService>();
        builder.Services.AddScoped<NewsletterService>();
        builder.Services.AddScoped<ContactService>();
        builder.Services.AddScoped<AdService>();
        builder.Services.AddScoped<ArticleCategoryService>();
        builder.Services.AddScoped<AuthorService>();
        builder.Services.AddScoped<ArticleService>();
        builder.Services.AddScoped<RequestArticleService>();

        return builder;
    }
}
