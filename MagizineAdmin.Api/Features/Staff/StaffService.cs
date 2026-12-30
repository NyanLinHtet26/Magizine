using System.Text;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using MagizineAdmin.Api.Features.Activity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Staff;

public sealed class StaffService
{
    private readonly MagizineDbContext _db;
    private readonly PasswordHasher _passwordHasher;
    private readonly TimeProvider _timeProvider;
    private readonly StaffActivityLogger _activityLogger;
    private readonly ILogger<StaffService> _logger;

    public StaffService(
        MagizineDbContext db,
        PasswordHasher passwordHasher,
        TimeProvider timeProvider,
        StaffActivityLogger activityLogger,
        ILogger<StaffService> logger)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _timeProvider = timeProvider;
        _activityLogger = activityLogger;
        _logger = logger;
    }

    public async Task<Result<PagedResult<StaffAccountResModel>>> ListAsync(
        StaffListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = _db.TblAdmins.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(req.SearchKeyword))
            {
                var keyword = req.SearchKeyword.Trim().ToLowerInvariant();
                query = query.Where(admin =>
                    admin.Username.ToLower().Contains(keyword)
                    || admin.Email.ToLower().Contains(keyword));
            }

            if (!string.IsNullOrWhiteSpace(req.Role))
            {
                if (!req.Role.TryToEnum(out EnumAdminRole parsedRole))
                {
                    return Result<PagedResult<StaffAccountResModel>>.Success(
                        PagedResult<StaffAccountResModel>.Empty(pageReq.Page, pageReq.PageSize));
                }

                var roleValue = parsedRole.ToDbString();
                query = query.Where(admin => admin.Role == roleValue);
            }

            if (req.IsActive.HasValue)
            {
                query = query.Where(admin => admin.IsActive == req.IsActive.Value);
            }

            var ordered = query
                .OrderByDescending(admin => admin.CreatedAt)
                .ThenBy(admin => admin.Username);

            var paged = await ordered.ToPagedResultAsync(
                admin => new StaffAccountResModel
                {
                    AdminId = admin.AdminId,
                    Username = admin.Username,
                    Email = admin.Email,
                    Role = admin.Role,
                    IsActive = admin.IsActive,
                    LastLoginAt = admin.LastLoginAt,
                    CreatedAt = admin.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<StaffAccountResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<StaffAccountResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing staff accounts"));
        }
    }

    public async Task<Result<StaffAccountResModel>> CreateAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        CreateStaffReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            if (!req.Role.TryToEnum(out EnumAdminRole parsedRole))
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    "Role must be either Admin or Editor.");
            }

            if (Encoding.UTF8.GetByteCount(req.TemporaryPassword) > PasswordHasher.MaxPasswordBytes)
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    $"Temporary password may not exceed {PasswordHasher.MaxPasswordBytes} bytes.");
            }

            var username = req.Username.Trim().ToLowerInvariant();
            var email = req.Email.Trim().ToLowerInvariant();

            var usernameExists = await _db.TblAdmins
                .AsNoTracking()
                .AnyAsync(a => a.Username.ToLower() == username, ct);
            if (usernameExists)
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    "A staff account with this username already exists.");
            }

            var emailExists = await _db.TblAdmins
                .AsNoTracking()
                .AnyAsync(a => a.Email.ToLower() == email, ct);
            if (emailExists)
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    "A staff account with this email address already exists.");
            }

            var now = _timeProvider.GetUtcNow();
            var admin = new TblAdmin
            {
                AdminId = Ulid.NewUlid().ToString(),
                Username = username,
                Email = email,
                PasswordHash = _passwordHasher.Hash(req.TemporaryPassword),
                Role = parsedRole.ToDbString(),
                IsActive = true,
                CreatedAt = now,
                IsDeleted = false
            };

            _db.TblAdmins.Add(admin);
            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.CreateStaff,
                EnumRelatedEntityType.Admin.ToDbString(),
                admin.AdminId,
                $"Created {admin.Role} account for {admin.Username}.",
                ct);

            return Result<StaffAccountResModel>.Success(new StaffAccountResModel
            {
                AdminId = admin.AdminId,
                Username = admin.Username,
                Email = admin.Email,
                Role = admin.Role,
                IsActive = admin.IsActive,
                LastLoginAt = admin.LastLoginAt,
                CreatedAt = admin.CreatedAt
            });
        }
        catch (Exception ex)
        {
            return Result<StaffAccountResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error creating staff account '{Username}'", req.Username));
        }
    }

    public async Task<Result<bool>> ChangeRoleAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        ChangeStaffRoleReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            if (!req.Role.TryToEnum(out EnumAdminRole parsedRole))
            {
                return Result<bool>.Error(
                    JsonResource.Validation,
                    "Role must be either Admin or Editor.");
            }

            var target = await _db.TblAdmins
                .FirstOrDefaultAsync(a => a.AdminId == req.AdminId, ct);

            if (target is null)
            {
                return Result<bool>.Error(
                    JsonResource.NotExist,
                    "Staff account not found.");
            }

            var newRole = parsedRole.ToDbString();
            if (string.Equals(target.Role, newRole, StringComparison.Ordinal))
            {
                return Result<bool>.Success(true);
            }

            if (string.Equals(target.Role, MagizineClaims.AdminRole, StringComparison.Ordinal)
                && target.IsActive
                && parsedRole != EnumAdminRole.Admin)
            {
                var otherActiveAdmins = await _db.TblAdmins
                    .AsNoTracking()
                    .CountAsync(
                        a => a.AdminId != target.AdminId
                             && a.Role == MagizineClaims.AdminRole
                             && a.IsActive,
                        ct);

                if (otherActiveAdmins == 0)
                {
                    return Result<bool>.Error(
                        JsonResource.Validation,
                        "The last active administrator cannot be changed to Editor.");
                }
            }

            var previousRole = target.Role;
            target.Role = newRole;
            target.ActiveSessionId = null;
            target.RefreshTokenHash = null;
            target.RefreshTokenExpiresAt = null;
            target.PreviousRefreshTokenHash = null;
            target.PreviousRefreshTokenExpiresAt = null;
            target.UpdatedAt = _timeProvider.GetUtcNow();
            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.ChangeRole,
                EnumRelatedEntityType.Admin.ToDbString(),
                target.AdminId,
                $"Changed {target.Username} role from {previousRole} to {newRole}.",
                ct);

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error changing role for staff '{AdminId}'", req.AdminId));
        }
    }

    public async Task<Result<bool>> ChangeStatusAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        ChangeStaffStatusReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var target = await _db.TblAdmins
                .FirstOrDefaultAsync(a => a.AdminId == req.AdminId, ct);

            if (target is null)
            {
                return Result<bool>.Error(
                    JsonResource.NotExist,
                    "Staff account not found.");
            }

            if (target.IsActive == req.IsActive)
            {
                return Result<bool>.Success(true);
            }

            if (!req.IsActive && string.Equals(target.Role, MagizineClaims.AdminRole, StringComparison.Ordinal))
            {
                var otherActiveAdmins = await _db.TblAdmins
                    .AsNoTracking()
                    .CountAsync(
                        a => a.AdminId != target.AdminId
                             && a.Role == MagizineClaims.AdminRole
                             && a.IsActive,
                        ct);

                if (otherActiveAdmins == 0)
                {
                    return Result<bool>.Error(
                        JsonResource.Validation,
                        "The last active administrator cannot be paused.");
                }
            }

            target.IsActive = req.IsActive;
            target.UpdatedAt = _timeProvider.GetUtcNow();

            if (!req.IsActive)
            {
                target.ActiveSessionId = null;
                target.RefreshTokenHash = null;
                target.RefreshTokenExpiresAt = null;
                target.PreviousRefreshTokenHash = null;
                target.PreviousRefreshTokenExpiresAt = null;
            }

            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.PauseStaff,
                EnumRelatedEntityType.Admin.ToDbString(),
                target.AdminId,
                req.IsActive
                    ? $"Restored staff access for {target.Username}."
                    : $"Paused staff access for {target.Username}.",
                ct);

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error changing status for staff '{AdminId}'", req.AdminId));
        }
    }

    public async Task<Result<StaffAccountResModel>> DetailAsync(
        string adminId,
        CancellationToken ct = default)
    {
        try
        {
            var staff = await _db.TblAdmins
                .AsNoTracking()
                .Where(a => a.AdminId == adminId)
                .Select(a => new StaffAccountResModel
                {
                    AdminId = a.AdminId,
                    Username = a.Username,
                    Email = a.Email,
                    Role = a.Role,
                    IsActive = a.IsActive,
                    LastLoginAt = a.LastLoginAt,
                    CreatedAt = a.CreatedAt
                })
                .FirstOrDefaultAsync(ct);

            if (staff is null)
            {
                return Result<StaffAccountResModel>.Error(JsonResource.NotExist, "Staff account not found.");
            }

            return Result<StaffAccountResModel>.Success(staff);
        }
        catch (Exception ex)
        {
            return Result<StaffAccountResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error retrieving staff account '{AdminId}'", adminId));
        }
    }

    public async Task<Result<StaffAccountResModel>> UpdateAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        UpdateStaffReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            var target = await _db.TblAdmins
                .FirstOrDefaultAsync(a => a.AdminId == req.AdminId, ct);

            if (target is null)
            {
                return Result<StaffAccountResModel>.Error(JsonResource.NotExist, "Staff account not found.");
            }

            var username = req.Username.Trim().ToLowerInvariant();
            var email = req.Email.Trim().ToLowerInvariant();

            var usernameTaken = await _db.TblAdmins
                .AsNoTracking()
                .AnyAsync(a => a.AdminId != target.AdminId && a.Username.ToLower() == username, ct);
            if (usernameTaken)
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    "Another staff account is already using this username.");
            }

            var emailTaken = await _db.TblAdmins
                .AsNoTracking()
                .AnyAsync(a => a.AdminId != target.AdminId && a.Email.ToLower() == email, ct);
            if (emailTaken)
            {
                return Result<StaffAccountResModel>.Error(
                    JsonResource.Validation,
                    "Another staff account is already using this email address.");
            }

            target.Username = username;
            target.Email = email;
            target.UpdatedAt = _timeProvider.GetUtcNow();

            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.ChangeRole,
                EnumRelatedEntityType.Admin.ToDbString(),
                target.AdminId,
                $"Updated staff account details for {target.Username}.",
                ct);

            return Result<StaffAccountResModel>.Success(new StaffAccountResModel
            {
                AdminId = target.AdminId,
                Username = target.Username,
                Email = target.Email,
                Role = target.Role,
                IsActive = target.IsActive,
                LastLoginAt = target.LastLoginAt,
                CreatedAt = target.CreatedAt
            });
        }
        catch (Exception ex)
        {
            return Result<StaffAccountResModel>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error updating staff account '{AdminId}'", req.AdminId));
        }
    }

    public async Task<Result<bool>> DeleteAsync(
        string actorAdminId,
        string actorName,
        string actorRole,
        string targetAdminId,
        CancellationToken ct = default)
    {
        try
        {
            var target = await _db.TblAdmins
                .FirstOrDefaultAsync(a => a.AdminId == targetAdminId, ct);

            if (target is null)
            {
                return Result<bool>.Error(JsonResource.NotExist, "Staff account not found.");
            }

            if (string.Equals(target.Role, MagizineClaims.AdminRole, StringComparison.Ordinal) && target.IsActive)
            {
                var otherActiveAdmins = await _db.TblAdmins
                    .AsNoTracking()
                    .CountAsync(
                        a => a.AdminId != target.AdminId
                             && a.Role == MagizineClaims.AdminRole
                             && a.IsActive,
                        ct);

                if (otherActiveAdmins == 0)
                {
                    return Result<bool>.Error(
                        JsonResource.Validation,
                        "The last active administrator cannot be deleted.");
                }
            }

            var now = _timeProvider.GetUtcNow();
            target.IsActive = false;
            target.IsDeleted = true;
            target.DeletedAt = now;
            target.DeletedByAdminId = string.IsNullOrWhiteSpace(actorAdminId) ? null : actorAdminId;
            target.ActiveSessionId = null;
            target.RefreshTokenHash = null;
            target.RefreshTokenExpiresAt = null;
            target.PreviousRefreshTokenHash = null;
            target.PreviousRefreshTokenExpiresAt = null;
            target.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);

            await _activityLogger.RecordAsync(
                actorAdminId,
                actorName,
                actorRole,
                EnumStaffActivityAction.PauseStaff,
                EnumRelatedEntityType.Admin.ToDbString(),
                target.AdminId,
                $"Removed staff account {target.Username}.",
                ct);

            return Result<bool>.Success(true);
        }
        catch (Exception ex)
        {
            return Result<bool>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error deleting staff account '{AdminId}'", targetAdminId));
        }
    }
}
