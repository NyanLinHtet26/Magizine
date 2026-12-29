using Magizine.Shared.Models.Admin;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Staff;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/staff")]
public sealed class StaffController : ControllerBase
{
    private readonly StaffService _staffService;

    public StaffController(StaffService staffService)
    {
        _staffService = staffService;
    }

    private string CurrentAdminId => User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;
    private string CurrentAdminName => User.FindFirst(MagizineClaims.UserName)?.Value ?? "Admin";
    private string CurrentAdminRole => User.FindFirst(MagizineClaims.Role)?.Value ?? MagizineClaims.AdminRole;

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] StaffListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _staffService.ListAsync(reqModel ?? new StaffListReqModel(), ct);
        return Ok(result);
    }

    [HttpPost("Create")]
    public async Task<IActionResult> Create([FromBody] CreateStaffReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.CreateAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel,
            ct);
        return Ok(result);
    }

    [HttpPost("ChangeRole")]
    public async Task<IActionResult> ChangeRole([FromBody] ChangeStaffRoleReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.ChangeRoleAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel,
            ct);
        return Ok(result);
    }

    [HttpPost("ChangeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] ChangeStaffStatusReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.ChangeStatusAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel,
            ct);
        return Ok(result);
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> Detail([FromBody] StaffIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.DetailAsync(reqModel.AdminId, ct);
        return Ok(result);
    }

    [HttpPost("Update")]
    public async Task<IActionResult> Update([FromBody] UpdateStaffReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.UpdateAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel,
            ct);
        return Ok(result);
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] StaffIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _staffService.DeleteAsync(
            CurrentAdminId,
            CurrentAdminName,
            CurrentAdminRole,
            reqModel.AdminId,
            ct);
        return Ok(result);
    }
}
