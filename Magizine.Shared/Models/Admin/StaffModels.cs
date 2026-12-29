using System.ComponentModel.DataAnnotations;

namespace Magizine.Shared.Models.Admin;

public sealed class StaffListReqModel
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;

    [StringLength(100)]
    public string? SearchKeyword { get; set; }

    [StringLength(30)]
    public string? Role { get; set; }

    public bool? IsActive { get; set; }
}

public sealed class CreateStaffReqModel
{
    [Required(ErrorMessage = "Username is required.")]
    [StringLength(50, MinimumLength = 3, ErrorMessage = "Username must be between 3 and 50 characters.")]
    public string Username { get; set; } = null!;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(100)]
    public string Email { get; set; } = null!;

    [Required(ErrorMessage = "Temporary password is required.")]
    [StringLength(72, MinimumLength = 8, ErrorMessage = "Temporary password must be between 8 and 72 characters.")]
    public string TemporaryPassword { get; set; } = null!;

    [Required(ErrorMessage = "Role is required.")]
    [StringLength(30)]
    public string Role { get; set; } = null!;
}

public sealed class ChangeStaffRoleReqModel
{
    [Required(ErrorMessage = "AdminId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdminId { get; set; } = null!;

    [Required(ErrorMessage = "Role is required.")]
    [StringLength(30)]
    public string Role { get; set; } = null!;
}

public sealed class ChangeStaffStatusReqModel
{
    [Required(ErrorMessage = "AdminId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdminId { get; set; } = null!;

    public bool IsActive { get; set; }
}

public sealed class StaffIdReqModel
{
    [Required(ErrorMessage = "AdminId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdminId { get; set; } = null!;
}

public sealed class UpdateStaffReqModel
{
    [Required(ErrorMessage = "AdminId is required.")]
    [StringLength(26, MinimumLength = 26)]
    public string AdminId { get; set; } = null!;

    [Required(ErrorMessage = "Username is required.")]
    [StringLength(50, MinimumLength = 3, ErrorMessage = "Username must be between 3 and 50 characters.")]
    public string Username { get; set; } = null!;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    [StringLength(100)]
    public string Email { get; set; } = null!;
}

public sealed class StaffAccountResModel
{
    public string AdminId { get; set; } = null!;
    public string Username { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string Role { get; set; } = null!;
    public bool IsActive { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
