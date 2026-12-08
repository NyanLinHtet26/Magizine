using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.DataBase.Paging;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models;
using Magizine.Shared.Models.ArticleCategory;
using Magizine.Shared.Models.Paging;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MagizineAdmin.Api.Features.ArticleCategory;

public class ArticleCategoryService
{
    private readonly MagizineDbContext _db;
    private readonly DapperService _dapperService;
    private readonly ILogger<ArticleCategoryService> _logger;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public ArticleCategoryService(
        MagizineDbContext db,
        DapperService dapperService,
        ILogger<ArticleCategoryService> logger,
        IHttpContextAccessor httpContextAccessor)
    {
        _db = db;
        _dapperService = dapperService;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
    }

    private string? AuthorizedAdminId => _httpContextAccessor.HttpContext?.User?.FindFirst(MagizineClaims.Subject)?.Value;

    public async Task<Result<PagedResult<ArticleCategoryResModel>>> GetArticleCategoryList(PageRequest reqModel, CancellationToken ct = default)
    {
        try
        {
            var parameters = new
            {
                p_search_keyword = (string?)null, // PageRequest doesn't have search keyword
                p_is_active = (bool?)null,
                p_page = reqModel.Page,
                p_page_size = reqModel.PageSize
            };

            var paged = await _dapperService.GetPagedListAsync<ArticleCategoryResModel>(
                "fn_get_article_category_list", 
                parameters, 
                "ArticleCategoryId", 
                reqModel);

            return Result<PagedResult<ArticleCategoryResModel>>.Success(paged);
        }
        catch (Exception ex)
        {
            return Result<PagedResult<ArticleCategoryResModel>>.Error(ex, "ME#999", e => _logger.LogError(e, "Error retrieving list"));
        }
    }

    public async Task<Result<ArticleCategoryResModel>> GetArticleCategoryById(ArticleCategoryDetailReqModel reqModel, CancellationToken ct = default)
    {
        try
        {
            var category = await _dapperService.GetFirstOrDefaultAsync<ArticleCategoryResModel>(
                "fn_get_article_category_by_id", 
                new { p_category_id = reqModel.ArticleCategoryId });

            if (category == null)
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.NotExist, "Category not found.");
            }

            return Result<ArticleCategoryResModel>.Success(category);
        }
        catch (Exception ex)
        {
            return Result<ArticleCategoryResModel>.Error(ex, "ME#999", e => _logger.LogError(e, "Error"));
        }
    }

    public async Task<Result<ArticleCategoryResModel>> CreateArticleCategory(CreateArticleCategoryReqModel req, CancellationToken ct = default)
    {
        try
        {
            var slug = string.IsNullOrWhiteSpace(req.Slug) ? Slugify(req.Name) : req.Slug;
            if (slug.Length > 30) slug = slug[..30].TrimEnd('-');

            #region Validation
            var isDuplicateNameOrSlug = await _db.TblArticleCategories
                .AnyAsync(c => c.Name == req.Name || c.Slug == slug, ct);
            if (isDuplicateNameOrSlug)
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.Validation, "A category with the same Name or Slug already exists.");
            }

            var isDuplicateSortOrder = await _db.TblArticleCategories
                .AnyAsync(c => c.SortOrder == req.SortOrder, ct);
            if (isDuplicateSortOrder)
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.Validation, "A category with this Sort Order already exists.");
            }
            #endregion

            var category = new TblArticleCategory
            {
                ArticleCategoryId = Ulid.NewUlid().ToString(),
                Name = req.Name,
                Slug = slug,
                Description = req.Description,
                SortOrder = req.SortOrder,
                CreatedAt = DateTime.UtcNow
            };

            _db.TblArticleCategories.Add(category);

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.Validation, "A category with this slug already exists.");
            }

            var result = new ArticleCategoryResModel
            {
                ArticleCategoryId = category.ArticleCategoryId,
                Name = category.Name,
                Slug = category.Slug,
                Description = category.Description,
                SortOrder = category.SortOrder,
                CreatedAt = category.CreatedAt,
                UpdatedAt = category.UpdatedAt
            };

            return Result<ArticleCategoryResModel>.Success(result);
        }
        catch (Exception ex)
        {
            return Result<ArticleCategoryResModel>.Error(ex, "ME#999", e => _logger.LogError(e, "Error"));
        }
    }

    public async Task<Result<ArticleCategoryResModel>> UpdateArticleCategory(UpdateArticleCategoryReqModel req, CancellationToken ct = default)
    {
        try
        {
            var category = await _db.TblArticleCategories
                .FirstOrDefaultAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);

            if (category == null)
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.NotExist, "Category not found.");
            }

            var slug = string.IsNullOrWhiteSpace(req.Slug) ? Slugify(req.Name) : req.Slug;
            if (slug.Length > 30) slug = slug[..30].TrimEnd('-');

            category.Name = req.Name;
            category.Slug = slug;
            category.Description = req.Description;
            category.SortOrder = req.SortOrder;
            category.UpdatedAt = DateTime.UtcNow;

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                return Result<ArticleCategoryResModel>.Error(JsonResource.Validation, "A category with this slug already exists.");
            }

            var result = new ArticleCategoryResModel
            {
                ArticleCategoryId = category.ArticleCategoryId,
                Name = category.Name,
                Slug = category.Slug,
                Description = category.Description,
                SortOrder = category.SortOrder,
                CreatedAt = category.CreatedAt,
                UpdatedAt = category.UpdatedAt
            };

            return Result<ArticleCategoryResModel>.Success(result);
        }
        catch (Exception ex)
        {
            return Result<ArticleCategoryResModel>.Error(ex, "ME#999", e => _logger.LogError(e, "Error"));
        }
    }

    public async Task<Result<string>> DeleteArticleCategory(ArticleCategoryDetailReqModel req, CancellationToken ct = default)
    {
        try
        {
            var category = await _db.TblArticleCategories
                .FirstOrDefaultAsync(c => c.ArticleCategoryId == req.ArticleCategoryId, ct);

            if (category == null)
            {
                return Result<string>.Error(JsonResource.NotExist, "Category not found.");
            }

            category.IsDeleted = true;
            category.DeletedAt = DateTime.UtcNow;
            
            var adminId = AuthorizedAdminId;
            if (!string.IsNullOrWhiteSpace(adminId))
            {
                category.DeletedByAdminId = adminId;
            }

            await _db.SaveChangesAsync(ct);
            
            return Result<string>.Success("Category deleted successfully.");
        }
        catch (Exception ex)
        {
            return Result<string>.Error(ex, "ME#999", e => _logger.LogError(e, "Error"));
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
        => (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
           || (ex.InnerException?.Message.Contains("UNIQUE KEY", StringComparison.OrdinalIgnoreCase) == true)
           || (ex.InnerException?.Message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) == true);

    private static string Slugify(string input)
    {
        var result = new System.Text.StringBuilder(input.Length);
        bool prevWasHyphen = true;

        foreach (var c in input.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
                prevWasHyphen = false;
            }
            else if (!prevWasHyphen)
            {
                result.Append('-');
                prevWasHyphen = true;
            }
        }

        while (result.Length > 0 && result[^1] == '-')
        {
            result.Remove(result.Length - 1, 1);
        }

        return result.Length == 0 ? "category" : result.ToString();
    }
}
