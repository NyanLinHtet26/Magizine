extern alias PublicApi;

using FluentAssertions;
using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models.Article;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.Article;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using AuthorArticleService = PublicApi::MagizinePublic.Api.Features.AuthorArticle.AuthorArticleService;

namespace Magizine.Tests.Features.Article;

public sealed class ArticleRulesTests
{
    private static readonly byte[] MinimalJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    [Fact]
    public async Task AuthorCreate_RejectsGalleryWithoutCover()
    {
        using var db = CreateDb();
        await SeedCategoryAndAuthorAsync(db, "01JCAT00000000000000000001", "01JAUT00000000000000000001");

        var storage = new Mock<IFileStorageService>();
        var service = new AuthorArticleService(
            db,
            new DapperService(),
            storage.Object,
            new StoryHtmlSanitizer(),
            NullLogger<AuthorArticleService>.Instance);

        var result = await service.CreateArticleAsync("01JAUT00000000000000000001", new CreateRequestArticleReqModel
        {
            Title = "Gallery Without Cover",
            Body = "<p>Body text</p>",
            ArticleCategoryId = "01JCAT00000000000000000001",
            Status = "Draft",
            GalleryItems = [new ArticlePhotoUploadItem { File = CreateJpeg("g1.jpg") }]
        });

        result.IsError.Should().BeTrue();
        result.RespCode.Should().Be(JsonResource.Validation);
        result.RespDesp.Should().Contain("cover photo");
    }

    [Fact]
    public async Task AuthorUpdate_RejectsTotalGalleryAbove10_AndBlocksRemoveCoverWithGallery()
    {
        using var db = CreateDb();
        const string catId = "01JCAT00000000000000000002";
        const string authorId = "01JAUT00000000000000000002";
        const string reqId = "01JREQ00000000000000000002";

        await SeedCategoryAndAuthorAsync(db, catId, authorId);
        db.TblRequestArticles.Add(new TblRequestArticle
        {
            RequestArticleId = reqId,
            Title = "Draft With Photos",
            Slug = "draft-with-photos",
            Body = "<p>Body</p>",
            PhotoUrl = "/uploads/articles/cover.jpg",
            ArticleCategoryId = catId,
            AuthorId = authorId,
            Status = EnumRequestArticleStatus.Draft.ToDbString(),
            CreatedAt = DateTimeOffset.UtcNow
        });

        for (var i = 1; i <= 6; i++)
        {
            db.TblArticlePhotos.Add(new TblArticlePhoto
            {
                ArticlePhotoId = $"01JPHO0000000000000000000{i}",
                RequestArticleId = reqId,
                PhotoUrl = $"/uploads/articles/photo{i}.jpg",
                SortOrder = i,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();

        var storage = new Mock<IFileStorageService>();
        var service = new AuthorArticleService(
            db,
            new DapperService(),
            storage.Object,
            new StoryHtmlSanitizer(),
            NullLogger<AuthorArticleService>.Instance);

        var overLimit = await service.UpdateArticleAsync(authorId, new UpdateRequestArticleReqModel
        {
            RequestArticleId = reqId,
            Title = "Draft With Too Many Photos",
            Body = "<p>Body</p>",
            ArticleCategoryId = catId,
            NewGalleryItems = Enumerable.Range(1, 5)
                .Select(n => new ArticlePhotoUploadItem { File = CreateJpeg($"extra{n}.jpg") })
                .ToList()
        });

        overLimit.IsError.Should().BeTrue();
        overLimit.RespCode.Should().Be(JsonResource.Validation);
        overLimit.RespDesp.Should().Contain("Maximum 10");

        var removeCover = await service.UpdateArticleAsync(authorId, new UpdateRequestArticleReqModel
        {
            RequestArticleId = reqId,
            Title = "Draft Removing Cover",
            Body = "<p>Body</p>",
            ArticleCategoryId = catId,
            RemoveCover = true
        });

        removeCover.IsError.Should().BeTrue();
        removeCover.RespCode.Should().Be(JsonResource.Validation);
        removeCover.RespDesp.Should().Contain("cover photo");
    }

    [Fact]
    public async Task AuthorSubmitPaths_RequireNonEmptyReadableBody()
    {
        using var db = CreateDb();
        const string catId = "01JCAT00000000000000000003";
        const string authorId = "01JAUT00000000000000000003";
        const string reqId = "01JREQ00000000000000000003";

        await SeedCategoryAndAuthorAsync(db, catId, authorId);
        db.TblRequestArticles.Add(new TblRequestArticle
        {
            RequestArticleId = reqId,
            Title = "Empty Body Draft",
            Slug = "empty-body-draft",
            Body = "<p><br></p>",
            ArticleCategoryId = catId,
            AuthorId = authorId,
            Status = EnumRequestArticleStatus.Draft.ToDbString(),
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = new AuthorArticleService(
            db,
            new DapperService(),
            new Mock<IFileStorageService>().Object,
            new StoryHtmlSanitizer(),
            NullLogger<AuthorArticleService>.Instance);

        var createSubmitted = await service.CreateArticleAsync(authorId, new CreateRequestArticleReqModel
        {
            Title = "Empty Submit",
            Body = "<script>alert(1)</script>",
            ArticleCategoryId = catId,
            Status = "Submitted"
        });
        createSubmitted.IsError.Should().BeTrue();
        createSubmitted.RespCode.Should().Be(JsonResource.Validation);

        var updateSubmitted = await service.UpdateArticleAsync(authorId, new UpdateRequestArticleReqModel
        {
            RequestArticleId = reqId,
            Title = "Still Empty",
            Body = "   ",
            ArticleCategoryId = catId,
            Status = "Submitted"
        });
        updateSubmitted.IsError.Should().BeTrue();
        updateSubmitted.RespCode.Should().Be(JsonResource.Validation);

        var directSubmit = await service.SubmitForReviewAsync(authorId, new RequestArticleDetailReqModel
        {
            RequestArticleId = reqId
        });
        directSubmit.IsError.Should().BeTrue();
        directSubmit.RespCode.Should().Be(JsonResource.Validation);
    }

    [Fact]
    public async Task AdminChangeArticleStatus_PreservesFlagsAndPublishedAt_AndRejectsNumericStatus()
    {
        using var db = CreateDb();
        const string catId = "01JCAT00000000000000000004";
        const string authorId = "01JAUT00000000000000000004";
        const string articleId = "01JART00000000000000000004";

        await SeedCategoryAndAuthorAsync(db, catId, authorId);
        var originalPublishedAt = new DateTimeOffset(2026, 1, 15, 8, 30, 0, TimeSpan.Zero);
        db.TblArticles.Add(new TblArticle
        {
            ArticleId = articleId,
            Title = "Curated Feature",
            Slug = "curated-feature",
            Body = "<p>Body</p>",
            ArticleCategoryId = catId,
            AuthorId = authorId,
            Status = EnumArticleStatus.Published.ToDbString(),
            PublishedAt = originalPublishedAt,
            IsFeatured = true,
            IsSpotlight = true,
            CreatedAt = originalPublishedAt
        });
        await db.SaveChangesAsync();

        var service = new ArticleService(
            db,
            new DapperService(),
            new Mock<IFileStorageService>().Object,
            new StoryHtmlSanitizer(),
            new HttpContextAccessor(),
            NullLogger<ArticleService>.Instance);

        var numericReject = await service.ChangeArticleStatus(new ChangeArticleStatusReqModel
        {
            ArticleId = articleId,
            Status = "999"
        });
        numericReject.IsError.Should().BeTrue();
        numericReject.RespCode.Should().Be(JsonResource.Validation);

        // Archiving without specifying IsFeatured / IsSpotlight must preserve both flags and PublishedAt.
        var archive = await service.ChangeArticleStatus(new ChangeArticleStatusReqModel
        {
            ArticleId = articleId,
            Status = "Archived"
        });
        archive.IsSuccess.Should().BeTrue();

        var stored = await db.TblArticles.SingleAsync(a => a.ArticleId == articleId);
        stored.Status.Should().Be("Archived");
        stored.IsFeatured.Should().BeTrue();
        stored.IsSpotlight.Should().BeTrue();
        stored.PublishedAt.Should().Be(originalPublishedAt);

        // Republishing must keep original PublishedAt rather than overwriting it.
        var republish = await service.ChangeArticleStatus(new ChangeArticleStatusReqModel
        {
            ArticleId = articleId,
            Status = "Published",
            IsSpotlight = false
        });
        republish.IsSuccess.Should().BeTrue();
        stored.PublishedAt.Should().Be(originalPublishedAt);
        stored.IsFeatured.Should().BeTrue();
        stored.IsSpotlight.Should().BeFalse();
    }

    [Fact]
    public async Task LocalFileStorageService_DeletesFileWhenUploadPathHasTrailingSlash()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"MagizineTrailingSlash_{Ulid.NewUlid()}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var envMock = new Mock<IWebHostEnvironment>();
            envMock.Setup(e => e.ContentRootPath).Returns(tempRoot);

            var options = Options.Create(new FileStorageOptions
            {
                UploadPath = tempRoot + Path.DirectorySeparatorChar,
                RequestPath = "/uploads",
                MaxFileSizeBytes = 5 * 1024 * 1024
            });

            var sut = new LocalFileStorageService(options, envMock.Object, NullLogger<LocalFileStorageService>.Instance);
            var saved = await sut.SavePhotoAsync(CreateJpeg("trailing.jpg"), "articles");
            saved.IsSuccess.Should().BeTrue();

            var physicalPath = Path.Combine(tempRoot, "articles", Path.GetFileName(saved.Data!));
            File.Exists(physicalPath).Should().BeTrue();

            await sut.DeletePhotosAsync([saved.Data!]);
            File.Exists(physicalPath).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static MagizineDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<MagizineDbContext>()
            .UseInMemoryDatabase($"ArticleRules_{Guid.NewGuid():N}")
            .Options;
        return new MagizineDbContext(options);
    }

    private static async Task SeedCategoryAndAuthorAsync(MagizineDbContext db, string catId, string authorId)
    {
        db.TblArticleCategories.Add(new TblArticleCategory
        {
            ArticleCategoryId = catId,
            Name = "Essays",
            Slug = "essays",
            SortOrder = 1
        });
        db.TblAuthors.Add(new TblAuthor
        {
            AuthorId = authorId,
            FirstName = "Ada",
            LastName = "Writer",
            Email = "ada@example.test",
            PasswordHash = "hash",
            Slug = "ada-writer",
            IsApproved = true,
            IsActive = true
        });
        await db.SaveChangesAsync();
    }

    private static IFormFile CreateJpeg(string fileName)
    {
        var stream = new MemoryStream(MinimalJpeg);
        return new FormFile(stream, 0, MinimalJpeg.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/jpeg"
        };
    }
}
