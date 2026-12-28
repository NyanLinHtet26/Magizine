using Magizine.DataBase;
using Magizine.DataBase.Models;
using Magizine.Shared.Enums;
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
            FirstName = "Test", LastName = "Reader", PasswordHash = "not-used", IsActive = true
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
            ArticleCategoryId = "category", Title = "Pitch", Slug = "pitch",
            Status = EnumRequestArticleStatus.Pitched.ToDbString()
        };
        db.AddRange(reader, existing, pitch,
            new TblArticleCategory { ArticleCategoryId = "category", Name = "Category", Slug = "category" });
        await db.SaveChangesAsync();

        var service = new RequestArticleService(db, new DapperService(), new PasswordHasher(),
            new HttpContextAccessor(), NullLogger<RequestArticleService>.Instance);
        var before = await service.ListWritingAccountsAsync();
        Assert.False(Assert.Single(before.Data!).WritingOpen);

        var result = await service.ResolveWritingAsync(new OpenWritingReqModel
        {
            ReaderId = reader.ReaderId, RequestArticleId = pitch.RequestArticleId, Decision = "Open"
        });

        Assert.Null(existing.ReaderId);
        if (emailCollision)
        {
            Assert.False(result.IsSuccess);
            Assert.Equal("ME#409", result.RespCode);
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
        }
    }
}
