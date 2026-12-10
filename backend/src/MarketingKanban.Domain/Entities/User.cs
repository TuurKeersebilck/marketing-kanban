using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Identity;

namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A person who can sign in. Derives from the Identity POCO (Microsoft.Extensions.Identity.Stores,
/// no EF or ASP.NET dependency) so login (#7) works on this same table.
/// </summary>
public class User : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public WorkspaceRole WorkspaceRole { get; set; } = WorkspaceRole.Member;

    /// <summary>A disabled user can't sign in and has no permissions, but stays visible on old assignments.</summary>
    public bool IsDisabled { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
