using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Auth;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MagizineAdmin.Api.Features.Auth;

[ApiController]
[Route("api/admin/auth")]
public sealed class AuthController : ControllerBase
{
    private const string RefreshCookiePath = "/api/admin/auth";
    private readonly AuthService _authService;
    private readonly IWebHostEnvironment _environment;
    private readonly AuthCookieOptions _cookieOptions;

    public AuthController(
        AuthService authService,
        IWebHostEnvironment environment,
        IOptions<AuthCookieOptions>? cookieOptions = null)
    {
        _authService = authService;
        _environment = environment;
        _cookieOptions = cookieOptions?.Value ?? new AuthCookieOptions();
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("Login")]
    public async Task<IActionResult> Login([FromBody] AdminLoginReqModel reqModel, CancellationToken ct)
    {
        var result = await _authService.LoginAsync(reqModel, ct);
        if (!result.IsSuccess || result.Data is null)
        {
            return Ok(Result<AdminLoginResModel>.Error(result.RespCode, result.RespDesp));
        }

        WriteAuthCookies(
            result.Data.RawRefreshToken,
            result.Data.Response.RefreshTokenExpiresAt);

        return Ok(new Result<AdminLoginResModel>
        {
            Data = result.Data.Response,
            RespCode = JsonResource.Success,
            RespDesp = result.RespDesp,
            RespType = EnumRespType.Success
        });
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    [HttpPost("Refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenReqModel? reqModel, CancellationToken ct)
    {
        var rawRefreshToken = Request.Cookies[MagizineClaims.AdminRefreshTokenCookie];
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
        {
            rawRefreshToken = reqModel?.RefreshToken;
        }

        var result = await _authService.RefreshTokenAsync(rawRefreshToken, ct);
        if (!result.IsSuccess || result.Data is null)
        {
            return Ok(Result<AdminLoginResModel>.Error(result.RespCode, result.RespDesp));
        }

        WriteAuthCookies(
            result.Data.RawRefreshToken,
            result.Data.Response.RefreshTokenExpiresAt);

        return Ok(new Result<AdminLoginResModel>
        {
            Data = result.Data.Response,
            RespCode = JsonResource.Success,
            RespDesp = result.RespDesp,
            RespType = EnumRespType.Success
        });
    }

    [AllowAnonymous]
    [HttpPost("Logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var rawRefreshToken = Request.Cookies[MagizineClaims.AdminRefreshTokenCookie];
        var result = await _authService.LogoutAsync(rawRefreshToken, ct);

        ClearAuthCookies();
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.StaffPolicy)]
    [HttpGet("Me")]
    [HttpPost("Me")]
    public async Task<IActionResult> GetMe(CancellationToken ct)
    {
        var result = await _authService.GetCurrentAdminProfileAsync(ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.StaffPolicy)]
    [HttpPost("UpdateProfile")]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateAdminProfileReqModel reqModel, CancellationToken ct)
    {
        var result = await _authService.UpdateProfileAsync(reqModel, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.StaffPolicy)]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("ChangePassword")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangeAdminPasswordReqModel reqModel, CancellationToken ct)
    {
        var result = await _authService.ChangePasswordAsync(reqModel, ct);
        if (result.IsSuccess)
        {
            ClearAuthCookies();
        }

        return Ok(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("ForgotPassword")]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordReqModel reqModel, CancellationToken ct)
    {
        var result = await _authService.ForgotPasswordAsync(reqModel, ct);
        return Ok(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth-strict")]
    [HttpPost("ResetPassword")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordReqModel reqModel, CancellationToken ct)
    {
        var result = await _authService.ResetPasswordAsync(reqModel, ct);
        if (result.IsSuccess)
        {
            ClearAuthCookies();
        }

        return Ok(result);
    }

    private void WriteAuthCookies(
        string? rawRefreshToken,
        DateTimeOffset refreshExpiresAt)
    {
        var isSecure = _cookieOptions.ResolveSecureFlag(_environment.IsDevelopment(), Request.IsHttps);

        // Only write a new refresh cookie on initial Login or Standard Rotation.
        // On a 30s Grace Period Hit, rawRefreshToken is null so the browser's already-rotated cookie stays intact.
        if (!string.IsNullOrWhiteSpace(rawRefreshToken))
        {
            Response.Cookies.Append(
                MagizineClaims.AdminRefreshTokenCookie,
                rawRefreshToken,
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = isSecure,
                    SameSite = SameSiteMode.Strict,
                    Path = RefreshCookiePath,
                    Expires = refreshExpiresAt,
                    IsEssential = true
                });
        }
    }

    private void ClearAuthCookies()
    {
        var isSecure = _cookieOptions.ResolveSecureFlag(_environment.IsDevelopment(), Request.IsHttps);

        Response.Cookies.Delete(
            MagizineClaims.AdminAccessTokenCookie,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = isSecure,
                SameSite = SameSiteMode.Lax,
                Path = "/"
            });

        Response.Cookies.Delete(
            MagizineClaims.AdminRefreshTokenCookie,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = isSecure,
                SameSite = SameSiteMode.Strict,
                Path = RefreshCookiePath
            });
    }
}
