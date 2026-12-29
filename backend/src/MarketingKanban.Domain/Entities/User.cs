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

    /// <summary>What everyone who was erased is called.</summary>
    public const string ErasedName = "Deleted user";

    /// <summary>
    /// When an admin erased their personal data (#240). The row stays, without a name or address, because tickets, comments
    /// and history point at it. Always disabled as well (a check constraint), so nothing about an erased account needs
    /// a rule of its own where a disabled one is already refused.
    /// </summary>
    public DateTimeOffset? ErasedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Whether a profile picture is set (#139); the bytes live in <see cref="UserAvatar"/>, never loaded with the user.</summary>
    public bool HasAvatar { get; set; }

    /// <summary>Goes up on every change and removal, never back: the picture's URL carries it, so caches never show an old one.</summary>
    public int AvatarVersion { get; set; }

    /// <summary>Relative; null without a picture, so the app shows initials.</summary>
    public static string? AvatarUrlOf(Guid userId, bool hasAvatar, int version) =>
        hasAvatar ? $"/api/users/{userId}/avatar?v={version}" : null;
}
