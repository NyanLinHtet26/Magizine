using System.Diagnostics;
using System.Text.Json.Serialization;
using Magizine.Shared.Enums;
using Magizine.Shared.Exceptions;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Load shared stage configuration (Config/appsettings.json + magizine-setting-{stage}.json +
// optional .local.json) with isolated AdminApi section flattening before user-secrets/env vars.
builder.AddMagizineStageConfig(ConfigurationExtension.AdminApiSection);

// Every service, the database, and JWT auth are registered from one place.
builder.AddModularService();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // Enums travel as names ("Success") rather than ordinals, so the wire
        // contract survives any future reordering of EnumRespType.
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());

        // Match the reference project: property names stay PascalCase on the wire.
        options.JsonSerializerOptions.PropertyNamingPolicy = null;
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(entry => entry.Value?.Errors.Count > 0)
                .ToDictionary(
                    entry => entry.Key,
                    entry => entry.Value!.Errors
                        .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                            ? "The input value is invalid."
                            : error.ErrorMessage)
                        .ToArray());

            var envelope = new ErrorEnvelope
            {
                RespType = EnumRespType.Error,
                RespCode = JsonResource.Validation,
                RespDesp = "One or more validation errors occurred.",
                TraceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier,
                Errors = errors
            };

            return new BadRequestObjectResult(envelope);
        };
    });

// The GlobalExceptionHandler writes its body with HttpResponse.WriteAsJsonAsync, which reads
// Http.Json's JsonOptions - a DIFFERENT type from the MVC options configured above. Without
// this second block a 500 serialises as camelCase + numeric enums while a 200 is PascalCase
// + string enums, and clients reading result.RespCode get undefined on errors.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.PropertyNamingPolicy = null;
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 2;
});

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

// Must run before HttpsRedirection, CORS, and Auth so IIS ARR reverse proxy headers
// restore Request.IsHttps (required for Secure HttpOnly auth cookies).
app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Magizine Admin API");
    });
}

// empty delegate => use the IExceptionHandler implementations registered above
app.UseExceptionHandler(_ => { });

// CORS runs before HttpsRedirection, RateLimiter, and Auth so preflights and error responses
// carry the expected Access-Control-* headers for allowlisted origins.
app.UseCors();

if (app.Services.GetRequiredService<IOptions<AuthCookieOptions>>().Value.RequireHttps)
{
    app.UseHttpsRedirection();
}

app.UseMagizineStaticFiles();

app.UseRateLimiter();

// Authentication must run BEFORE authorization: [Authorize] needs the principal that
// UseAuthentication populates. Reversed, every policy evaluates as anonymous and
// endpoints behind [Authorize] return 401 even with a valid token.
app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program { }
