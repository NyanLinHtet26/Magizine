using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
using Magizine.Shared.JsonResources;
using Magizine.Shared.Models.RequestArticle;
using Magizine.Shared.Security;
using Magizine.Shared.Services;
using MagizineAdmin.Api.Features.RequestArticle;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Magizine.Tests.Security;

public class WritingAccountLinkTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommissioningLinksTheSelectedReader_ButNeverClaimsAnExistingProfileByEmail(bool emailCollision)
    {
        var options = new DbContextOptionsBuilder<MagizineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new MagizineDbContext(options);
        var reader = new TblReader
        {
            ReaderId = "reader", Username = "reader", Email = "reader@example.test",
            FirstName = "Test", LastName = "Reader", PasswordHash = "not-used", IsActive = true,
            EmailVerifiedAt = DateTimeOffset.UtcNow
        };
        var existing = new TblAuthor
        {
            AuthorId = "existing", FirstName = "Existing", LastName = "Writer", Slug = "existing-writer",
            Email = emailCollision ? reader.Email : "writer@example.test",
            PasswordHash = "not-used", IsActive = true, IsApproved = true
        };
        var pitch = new TblRequestArticle
        {
            RequestArticleId = "pitch", ReaderId = reader.ReaderId, AuthorId = existing.AuthorId,
            ArticleCategoryId = "category", Title = "Pitch", SubTitle = "Test Reader",
            Body = "<p>First paragraph.</p><p>Second paragraph.</p>", Slug = "pitch",
            Status = EnumRequestArticleStatus.Pitched.ToDbString(),
            ReviewVersion = "rv-pitch-1"
        };
        db.AddRange(reader, existing, pitch,
            new TblArticleCategory { ArticleCategoryId = "category", Name = "Category", Slug = "category" });
        await db.SaveChangesAsync();

        var service = new RequestArticleService(
            db,
            new DapperService(),
            new PasswordHasher(),
            new StoryHtmlSanitizer(),
            new HttpContextAccessor(),
            NullLogger<RequestArticleService>.Instance);
        var before = await service.ListWritingAccountsAsync();
        Assert.False(Assert.Single(before.Data!.Items).WritingOpen);

        var result = await service.ResolveWritingAsync(new OpenWritingReqModel
        {
            ReaderId = reader.ReaderId, RequestArticleId = pitch.RequestArticleId, Decision = "Open"
        });

        Assert.Null(existing.ReaderId);
        if (emailCollision)
        {
            Assert.False(result.IsSuccess);
            Assert.Equal(JsonResource.Conflict, result.RespCode);
            Assert.Equal(EnumRequestArticleStatus.Pitched.ToDbString(), pitch.Status);
            Assert.Null(await db.TblAuthors.SingleOrDefaultAsync(author => author.ReaderId == reader.ReaderId));
        }
        else
        {
            Assert.True(result.IsSuccess, result.RespDesp);
            var linked = await db.TblAuthors.SingleAsync(author => author.ReaderId == reader.ReaderId);
            Assert.NotEqual(existing.AuthorId, linked.AuthorId);
            Assert.Equal(linked.AuthorId, pitch.AuthorId);
            Assert.Equal(EnumRequestArticleStatus.Draft.ToDbString(), pitch.Status);
            Assert.Null(pitch.SubTitle);
            Assert.Contains("\n\n", pitch.Body);
        }
    }

    [Fact]
    public async Task Decline_SetsDeclinedStatus_AndListWritingAccountsHidesDraftBodies()
    {
        var options = new DbContextOptionsBuilder<MagizineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new MagizineDbContext(options);

        var reader = new TblReader
        {
            ReaderId = "01JREADER00000000000000001", Username = "reader1", Email = "r1@example.test",
            FirstName = "A", LastName = "B", PasswordHash = "x", IsActive = true
        };
        var author = new TblAuthor
        {
            AuthorId = "01JAUTHOR00000000000000001", FirstName = "Letters", LastName = "Desk",
            Slug = "letters-desk", Email = "desk@example.test", PasswordHash = "x", IsActive = false, IsApproved = false
        };
        var pitched = new TblRequestArticle
        {
            RequestArticleId = "01JPITCH000000000000000001", ReaderId = reader.ReaderId, AuthorId = author.AuthorId,
            ArticleCategoryId = "01JCAT00000000000000000001", Title = "Waiting Pitch", Body = "Visible pitch body",
            Slug = "waiting-pitch", Status = EnumRequestArticleStatus.Pitched.ToDbString(),
            ReviewVersion = "rv-pitch-2"
        };
        var privateDraft = new TblRequestArticle
        {
            RequestArticleId = "01JDRAFT000000000000000001", ReaderId = reader.ReaderId, AuthorId = author.AuthorId,
            ArticleCategoryId = "01JCAT00000000000000000001", Title = "Private Draft", Body = "Secret unpublished draft",
            Slug = "private-draft", Status = EnumRequestArticleStatus.Draft.ToDbString(),
            ReviewVersion = "rv-draft-1"
        };
        db.AddRange(reader, author, pitched, privateDraft,
            new TblArticleCategory { ArticleCategoryId = "01JCAT00000000000000000001", Name = "Culture", Slug = "culture" });
        await db.SaveChangesAsync();

        var service = new RequestArticleService(
            db,
            new DapperService(),
            new PasswordHasher(),
            new StoryHtmlSanitizer(),
            new HttpContextAccessor(),
            NullLogger<RequestArticleService>.Instance);

        var listed = await service.ListWritingAccountsAsync();
        Assert.True(listed.IsSuccess);
        var pitches = Assert.Single(listed.Data!.Items).Pitches;
        Assert.Equal("Visible pitch body", pitches.Single(p => p.RequestArticleId == pitched.RequestArticleId).Body);
        Assert.Null(pitches.Single(p => p.RequestArticleId == privateDraft.RequestArticleId).Body);

        var declineResult = await service.ResolveWritingAsync(new OpenWritingReqModel
        {
            ReaderId = reader.ReaderId, RequestArticleId = pitched.RequestArticleId, Decision = "Decline"
        });

        Assert.True(declineResult.IsSuccess);
        Assert.Equal(EnumRequestArticleStatus.Declined.ToDbString(), pitched.Status);
    }

    [Fact]
    public async Task ResolveWriting_RefusesToSilentlyReactivatePausedAuthor()
    {
        var options = new DbContextOptionsBuilder<MagizineDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        using var db = new MagizineDbContext(options);

        var reader = new TblReader
        {
            ReaderId = "01JREADER00000000000000002", Username = "paused", Email = "paused@example.test",
            FirstName = "Paused", LastName = "Writer", PasswordHash = "x", IsActive = true
        };
        var pausedAuthor = new TblAuthor
        {
            AuthorId = "01JAUTHOR00000000000000002", ReaderId = reader.ReaderId,
            FirstName = "Paused", LastName = "Writer", Slug = "paused-writer",
            Email = reader.Email, PasswordHash = "x", IsActive = false, IsApproved = true
        };
        var pitch = new TblRequestArticle
        {
            RequestArticleId = "01JPITCH000000000000000002", ReaderId = reader.ReaderId, AuthorId = pausedAuthor.AuthorId,
            ArticleCategoryId = "01JCAT00000000000000000002", Title = "Second Pitch", Body = "Body",
            Slug = "second-pitch", Status = EnumRequestArticleStatus.Pitched.ToDbString(),
            ReviewVersion = "rv-pitch-3"
        };
        db.AddRange(reader, pausedAuthor, pitch,
            new TblArticleCategory { ArticleCategoryId = "01JCAT00000000000000000002", Name = "Essays", Slug = "essays" });
        await db.SaveChangesAsync();

        var service = new RequestArticleService(
            db,
            new DapperService(),
            new PasswordHasher(),
            new StoryHtmlSanitizer(),
            new HttpContextAccessor(),
            NullLogger<RequestArticleService>.Instance);

        var result = await service.ResolveWritingAsync(new OpenWritingReqModel
        {
            ReaderId = reader.ReaderId, RequestArticleId = pitch.RequestArticleId, Decision = "Open"
        });

        Assert.False(result.IsSuccess);
        Assert.Equal(JsonResource.Validation, result.RespCode);
        Assert.False(pausedAuthor.IsActive);
        Assert.Equal(EnumRequestArticleStatus.Pitched.ToDbString(), pitch.Status);
    }
}
