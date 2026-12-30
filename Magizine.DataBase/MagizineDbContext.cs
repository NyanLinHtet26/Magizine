using Magizine.DataBase.Models;
using Microsoft.EntityFrameworkCore;

namespace Magizine.DataBase;

/// <summary>
/// Hand-written behaviour layered on top of the scaffolded <see cref="AppDbContext"/>.
/// Lives outside EFContext/ so that re-running Doc\Rescaffold.ps1 never clobbers it.
/// </summary>
public class MagizineDbContext : AppDbContext
{
    // The scaffolded base constructor takes DbContextOptions<AppDbContext>, and
    // DbContextOptions<T> is not covariant, so rebuild the base options keyed by extension
    // type. That set carries the SQL Server provider and the resolved connection string.
    public MagizineDbContext(DbContextOptions<MagizineDbContext> options)
        : base(new DbContextOptions<AppDbContext>(
            options.Extensions.ToDictionary(extension => extension.GetType(), extension => extension)))
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Tbl_AboutAndAppData has no soft-delete columns.
        modelBuilder.Entity<TblAdmin>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblAuthor>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblArticleCategory>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblArticle>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblArticlePhoto>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblRequestArticle>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblContactMessage>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblNewsletter>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblNotification>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblAd>().HasQueryFilter(e => !e.IsDeleted);
        modelBuilder.Entity<TblReader>().HasQueryFilter(e => !e.IsDeleted);

        // Tbl_ReaderBookmark uses hard deletes, but its required navigations point to soft-deletable
        // TblArticle and TblReader. Matching filter eliminates EF Core warning 10622 and excludes
        // soft-deleted articles/readers from bookmark queries and counts.
        modelBuilder.Entity<TblReaderBookmark>()
            .HasQueryFilter(e => !e.Article.IsDeleted && !e.Reader.IsDeleted);

        // Tbl_ReaderAuthorSubscription uses hard deletes, but its required navigations point to
        // soft-deletable TblAuthor and TblReader. Matching filter eliminates EF Core warning 10622
        // and excludes soft-deleted authors/readers from follow lists and subscriber counts.
        modelBuilder.Entity<TblReaderAuthorSubscription>()
            .HasQueryFilter(e => !e.Author.IsDeleted && !e.Reader.IsDeleted);

        // Tbl_ArticleViewDaily & Tbl_TrendingOverride have required navigations to soft-deletable
        // entities; matching query filters eliminate EF Core warning 10622.
        modelBuilder.Entity<TblArticleViewDaily>()
            .HasQueryFilter(e => !e.Article.IsDeleted);

        modelBuilder.Entity<TblTrendingOverride>()
            .HasQueryFilter(e => !e.Article.IsDeleted && !e.SetByAdmin.IsDeleted);

        modelBuilder.Entity<TblRequestArticleWorkflowEvent>()
            .HasQueryFilter(e => !e.RequestArticle.IsDeleted);

        // A refresh or revocation may only update the session it originally read.
        modelBuilder.Entity<TblAdmin>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();
        modelBuilder.Entity<TblReader>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();
        modelBuilder.Entity<TblAuthor>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();
        modelBuilder.Entity<TblRequestArticle>().Property(e => e.ReviewVersion).IsConcurrencyToken();
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureReviewVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnsureReviewVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureReviewVersions()
    {
        foreach (var entry in ChangeTracker.Entries<TblRequestArticle>())
        {
            if (entry.State == EntityState.Added && string.IsNullOrWhiteSpace(entry.Entity.ReviewVersion))
            {
                entry.Entity.ReviewVersion = Ulid.NewUlid().ToString();
            }
        }
    }
}
