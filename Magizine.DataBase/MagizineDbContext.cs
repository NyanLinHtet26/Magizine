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
    // type. That set carries the Npgsql provider and the resolved connection string.
    public MagizineDbContext(DbContextOptions<MagizineDbContext> options)
        : base(new DbContextOptions<AppDbContext>(
            options.Extensions.ToDictionary(extension => extension.GetType(), extension => extension)))
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Tbl_AboutAndAppData is deliberately absent: it has no soft-delete columns.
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

        // A refresh or revocation may only update the session it originally read.
        modelBuilder.Entity<TblAdmin>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();
        modelBuilder.Entity<TblReader>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();
        modelBuilder.Entity<TblAuthor>().Property(e => e.RefreshTokenHash).IsConcurrencyToken();

        modelBuilder.Entity<TblAdmin>().Property(e => e.ActiveSessionId)
            .HasMaxLength(26).IsUnicode(false);

        modelBuilder.Entity<TblAuthor>(entity =>
        {
            entity.Property(e => e.ReaderId).HasMaxLength(26).IsUnicode(false);
            entity.HasIndex(e => e.ReaderId, "UX_Tbl_Author_ReaderId")
                .IsUnique().HasFilter("[ReaderId] IS NOT NULL");
            entity.HasOne<TblReader>().WithOne().HasForeignKey<TblAuthor>(e => e.ReaderId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_Author_Reader");
        });

        modelBuilder.Entity<TblRequestArticle>(entity =>
        {
            entity.Property(e => e.ReaderId)
                .HasMaxLength(26)
                .IsUnicode(false);
            entity.HasIndex(e => e.ReaderId, "IX_Tbl_RequestArticle_ReaderId");
            entity.HasOne(e => e.Reader)
                .WithMany(reader => reader.TblReaderPitches)
                .HasForeignKey(e => e.ReaderId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK_RequestArticle_Reader");
        });
    }
}
