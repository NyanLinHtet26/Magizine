using Magizine.Shared.Models.Office;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.Ad;

[Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
[ApiController]
[Route("api/admin/ad")]
public sealed class AdController : ControllerBase
{
    private readonly AdService _adService;

    public AdController(AdService adService)
    {
        _adService = adService;
    }

    private string CurrentAdminId => User.FindFirst(MagizineClaims.Subject)?.Value ?? string.Empty;

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] AdListReqModel? reqModel, CancellationToken ct)
    {
        var result = await _adService.ListAsync(reqModel ?? new AdListReqModel(), ct);
        return Ok(result);
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> Detail([FromBody] AdIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.DetailAsync(reqModel.AdId, ct);
        return Ok(result);
    }

    [HttpPost("Create")]
    [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    public async Task<IActionResult> Create([FromForm] CreateAdReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.CreateAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Update")]
    [RequestSizeLimit(FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageExtensions.MaxMultipartRequestSizeBytes)]
    public async Task<IActionResult> Update([FromForm] UpdateAdReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.UpdateAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("ChangeStatus")]
    public async Task<IActionResult> ChangeStatus([FromBody] ChangeAdStatusReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.ChangeStatusAsync(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] AdIdReqModel reqModel, CancellationToken ct)
    {
        var result = await _adService.DeleteAsync(CurrentAdminId, reqModel.AdId, ct);
        return Ok(result);
    }
}
