using Magizine.DataBase;
using Magizine.DataBase.Paging;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.Admin;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.Activity;

public sealed class ActivityService
{
    private static readonly TimeSpan YangonOffset = new(6, 30, 0);

    private readonly MagizineDbContext _db;
    private readonly ILogger<ActivityService> _logger;

    public ActivityService(
        MagizineDbContext db,
        ILogger<ActivityService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<Result<PagedResult<StaffActivityResModel>>> ListAsync(
        string callerAdminId,
        string callerRole,
        StaffActivityListReqModel req,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(callerAdminId))
            {
                return Result<PagedResult<StaffActivityResModel>>.Error(
                    JsonResource.Unauthorized,
                    "Authentication is required to view staff activity.");
            }

            var pageReq = PageRequest.Create(req.Page, req.PageSize);
            var query = _db.TblStaffActivities.AsNoTracking().AsQueryable();

            var isAdmin = string.Equals(callerRole, MagizineClaims.AdminRole, StringComparison.Ordinal);
            if (!isAdmin)
            {
                // Editors may only inspect their own activity log entries.
                query = query.Where(item => item.ActorAdminId == callerAdminId);
            }
            else if (!string.IsNullOrWhiteSpace(req.AdminId))
            {
                var filterAdminId = req.AdminId.Trim();
                query = query.Where(item => item.ActorAdminId == filterAdminId);
            }

            if (!string.IsNullOrWhiteSpace(req.Action))
            {
                if (!req.Action.TryToEnum(out EnumStaffActivityAction parsedAction))
                {
                    return Result<PagedResult<StaffActivityResModel>>.Success(
                        PagedResult<StaffActivityResModel>.Empty(pageReq.Page, pageReq.PageSize));
                }

                var actionValue = parsedAction.ToDbString();
                query = query.Where(item => item.Action == actionValue);
            }

            if (req.Year is >= 2000 and <= 2100)
            {
                if (req.Month is >= 1 and <= 12)
                {
                    var start = new DateTimeOffset(req.Year.Value, req.Month.Value, 1, 0, 0, 0, YangonOffset);
                    var end = start.AddMonths(1);
                    query = query.Where(item => item.CreatedAt >= start && item.CreatedAt < end);
                }
                else
                {
                    var start = new DateTimeOffset(req.Year.Value, 1, 1, 0, 0, 0, YangonOffset);
                    var end = start.AddYears(1);
                    query = query.Where(item => item.CreatedAt >= start && item.CreatedAt < end);
                }
            }

            var ordered = query
                .OrderByDescending(item => item.CreatedAt)
                .ThenByDescending(item => item.ActivityId);

            var paged = await ordered.ToPagedResultAsync(
                item => new StaffActivityResModel
                {
                    ActivityId = item.ActivityId,
                    ActorAdminId = item.ActorAdminId,
                    ActorName = item.ActorName,
                    ActorRole = item.ActorRole,
                    Action = item.Action,
                    EntityType = item.EntityType,
                    EntityId = item.EntityId,
                    Summary = item.Summary,
                    CreatedAt = item.CreatedAt
                },
                pageReq,
                ct);

            return Result<PagedResult<StaffActivityResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<StaffActivityResModel>>.Error(
                ex,
                JsonResource.Fail,
                e => _logger.LogError(e, "Error listing staff activity"));
        }
    }
}
