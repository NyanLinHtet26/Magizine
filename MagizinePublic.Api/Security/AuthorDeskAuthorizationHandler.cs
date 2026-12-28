using Magizine.DataBase;
using Magizine.Shared.Enums;
using Magizine.Shared.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace MagizinePublic.Api.Security;

/// <summary>
/// Authorization requirement verifying that the authenticated Public Reader has an active,
/// approved writing desk linked via <c>Tbl_Author.ReaderId</c>.
/// </summary>
public sealed class AuthorDeskRequirement : IAuthorizationRequirement;

public sealed class AuthorDeskAuthorizationHandler(
    MagizineDbContext db,
    CurrentAuthor currentAuthor) : AuthorizationHandler<AuthorDeskRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AuthorDeskRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var role = context.User.FindFirst(MagizineClaims.Role)?.Value;
        if (!role.TryToEnum(out EnumPublicRole parsedRole)
            || parsedRole is not (EnumPublicRole.Reader or EnumPublicRole.Author))
        {
            return;
        }

        var readerId = context.User.FindFirst(MagizineClaims.Subject)?.Value;
        if (string.IsNullOrWhiteSpace(readerId))
        {
            return;
        }

        var ct = context.Resource is HttpContext httpContext
            ? httpContext.RequestAborted
            : CancellationToken.None;

        var authorId = await db.TblAuthors
            .AsNoTracking()
            .Where(author => author.ReaderId == readerId && author.IsApproved && author.IsActive)
            .Select(author => author.AuthorId)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(authorId))
        {
            return;
        }

        currentAuthor.SetAuthorId(authorId);
        context.Succeed(requirement);
    }
}
