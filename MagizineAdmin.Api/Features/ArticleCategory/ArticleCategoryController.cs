using Magizine.Shared.Models.ArticleCategory;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MagizineAdmin.Api.Features.ArticleCategory;

[Authorize(Policy = MagizineClaims.StaffPolicy)]
[ApiController]
[Route("api/admin/article-category")]
public sealed class ArticleCategoryController : ControllerBase
{
    private readonly ArticleCategoryService _articleCategoryService;

    public ArticleCategoryController(ArticleCategoryService articleCategoryService)
    {
        _articleCategoryService = articleCategoryService;
    }

    [HttpPost("Detail")]
    public async Task<IActionResult> GetById([FromBody] ArticleCategoryDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _articleCategoryService.GetArticleCategoryById(reqModel, ct);
        return Ok(result);
    }

    [HttpPost("List")]
    public async Task<IActionResult> GetList([FromBody] PageRequest reqModel, CancellationToken ct)
    {
        var result = await _articleCategoryService.GetArticleCategoryList(reqModel, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
    [HttpPost("Create")]
    public async Task<IActionResult> Create([FromBody] CreateArticleCategoryReqModel reqModel, CancellationToken ct)
    {
        var result = await _articleCategoryService.CreateArticleCategory(reqModel, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
    [HttpPost("Update")]
    public async Task<IActionResult> Update([FromBody] UpdateArticleCategoryReqModel reqModel, CancellationToken ct)
    {
        var result = await _articleCategoryService.UpdateArticleCategory(reqModel, ct);
        return Ok(result);
    }

    [Authorize(Policy = MagizineClaims.AdminOnlyPolicy)]
    [HttpPost("Delete")]
    public async Task<IActionResult> Delete([FromBody] ArticleCategoryDetailReqModel reqModel, CancellationToken ct)
    {
        var result = await _articleCategoryService.DeleteArticleCategory(reqModel, ct);
        return Ok(result);
    }
}