using System;
using System.Collections.Generic;

namespace Magizine.DataBase.Models;

public partial class TblAdmin
{
    public string AdminId { get; set; } = null!;

    public string Username { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string PasswordHash { get; set; } = null!;

    public string Role { get; set; } = null!;

    public DateTimeOffset? LastLoginAt { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public bool IsDeleted { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public string? DeletedByAdminId { get; set; }

    public string? RefreshTokenHash { get; set; }

    public DateTimeOffset? RefreshTokenExpiresAt { get; set; }

    public string? PreviousRefreshTokenHash { get; set; }

    public DateTimeOffset? PreviousRefreshTokenExpiresAt { get; set; }

    public string? ActiveSessionId { get; set; }

    public virtual TblAdmin? DeletedByAdmin { get; set; }

    public virtual ICollection<TblAdmin> InverseDeletedByAdmin { get; set; } = new List<TblAdmin>();

    public virtual ICollection<TblAboutAndAppDatum> TblAboutAndAppData { get; set; } = new List<TblAboutAndAppDatum>();

    public virtual ICollection<TblAd> TblAds { get; set; } = new List<TblAd>();

    public virtual ICollection<TblArticleCategory> TblArticleCategories { get; set; } = new List<TblArticleCategory>();

    public virtual ICollection<TblArticlePhoto> TblArticlePhotos { get; set; } = new List<TblArticlePhoto>();

    public virtual ICollection<TblArticle> TblArticles { get; set; } = new List<TblArticle>();

    public virtual ICollection<TblAuthor> TblAuthors { get; set; } = new List<TblAuthor>();

    public virtual ICollection<TblContactMessage> TblContactMessageDeletedByAdmins { get; set; } = new List<TblContactMessage>();

    public virtual ICollection<TblContactMessage> TblContactMessageReadByAdmins { get; set; } = new List<TblContactMessage>();

    public virtual ICollection<TblNewsletter> TblNewsletters { get; set; } = new List<TblNewsletter>();

    public virtual ICollection<TblNotification> TblNotificationDeletedByAdmins { get; set; } = new List<TblNotification>();

    public virtual ICollection<TblNotification> TblNotificationRecipientAdmins { get; set; } = new List<TblNotification>();

    public virtual ICollection<TblReader> TblReaders { get; set; } = new List<TblReader>();

    public virtual ICollection<TblRequestArticle> TblRequestArticleDeletedByAdmins { get; set; } = new List<TblRequestArticle>();

    public virtual ICollection<TblRequestArticle> TblRequestArticleReviewedByAdmins { get; set; } = new List<TblRequestArticle>();

    public virtual ICollection<TblStaffActivity> TblStaffActivities { get; set; } = new List<TblStaffActivity>();

    public virtual ICollection<TblTrendingOverride> TblTrendingOverrideRemovedByAdmins { get; set; } = new List<TblTrendingOverride>();

    public virtual ICollection<TblTrendingOverride> TblTrendingOverrideSetByAdmins { get; set; } = new List<TblTrendingOverride>();
}
