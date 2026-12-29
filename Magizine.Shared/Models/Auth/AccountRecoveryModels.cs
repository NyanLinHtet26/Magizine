using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Auth;

public sealed class ForgotPasswordReqModel
{
    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(100)]
    public string Email { get; set; } = null!;
}

public sealed class ResetPasswordReqModel
{
    [Required(ErrorMessage = "Reset token is required.")]
    [StringLength(256)]
    public string Token { get; set; } = null!;

    [Required(ErrorMessage = "New password is required.")]
    [StringLength(72, MinimumLength = 8, ErrorMessage = "New password must be between 8 and 72 characters.")]
    public string NewPassword { get; set; } = null!;

    [Required(ErrorMessage = "Confirmation password is required.")]
    [Compare(nameof(NewPassword), ErrorMessage = "New password and confirmation password do not match.")]
    public string ConfirmPassword { get; set; } = null!;
}

public sealed class VerifyEmailReqModel
{
    [Required(ErrorMessage = "Verification token is required.")]
    [StringLength(256)]
    public string Token { get; set; } = null!;
}
