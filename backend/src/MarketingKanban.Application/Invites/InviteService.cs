using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Invites;

public enum InviteOutcome
{
    /// <summary>An invite email went out (new or replaced token).</summary>
    Invited,
    /// <summary>The email already had an account: added to the board directly and notified.</summary>
    AddedToBoard,
}

public sealed record InviteResult(InviteOutcome Outcome, string Email);

public sealed record InviteDetails(string Email, string WorkspaceName, IReadOnlyList<string> Boards);

public sealed class InviteService(
    IAppDbContext db,
    IAccessService access,
    ICurrentUser currentUser,
    EmailOutbox outbox,
    AppLinks links,
    IPasswordHasher<User> hasher,
    TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>Workspace Admins: invite someone to the workspace without a board.</summary>
    public async Task<InviteResult> InviteToWorkspaceAsync(string email, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        return await InviteAsync(email, null, null, ct);
    }

    /// <summary>Board Admins (and Workspace Admins): invite someone to this board with a role.</summary>
    public async Task<InviteResult> InviteToBoardAsync(Guid boardId, string email, BoardRole role, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardInvite, boardId, ct);
        return await InviteAsync(email, boardId, role, ct);
    }

    private async Task<InviteResult> InviteAsync(string email, Guid? boardId, BoardRole? role, CancellationToken ct)
    {
        email = email.Trim();
        var normalized = PasswordRules.Normalize(email);
        var now = time.GetUtcNow();
        var inviter = await db.Users.AsNoTracking().Where(u => u.Id == currentUser.UserId)
            .Select(u => u.DisplayName).SingleAsync(ct);
        var boardName = boardId is null ? null
            : await db.Boards.Where(b => b.Id == boardId).Select(b => b.Name).SingleAsync(ct);

        var existing = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (existing is not null)
            return await AddExistingUserAsync(existing, boardId, boardName, role, inviter, ct);

        var token = SecureTokens.Create();
        var invite = await db.Invites.SingleOrDefaultAsync(
            i => i.NormalizedEmail == normalized && i.BoardId == boardId && i.AcceptedAt == null, ct);
        if (invite is null)
        {
            invite = new Invite { Id = Guid.NewGuid(), NormalizedEmail = normalized, BoardId = boardId };
            db.Invites.Add(invite);
        }
        // New or resent: a fresh token replaces the old one, so an older link stops working.
        invite.Email = email;
        invite.BoardRole = role;
        invite.InvitedByUserId = currentUser.UserId!.Value;
        invite.TokenHash = SecureTokens.Hash(token);
        invite.CreatedAt = now;
        invite.ExpiresAt = now + Lifetime;

        var where = boardName is null ? Branding.WorkspaceName : $"the {boardName} board in {Branding.WorkspaceName}";
        var content = EmailTemplate.Render(Branding.WorkspaceName, $"{inviter} invited you to {Branding.WorkspaceName}",
        [
            $"{inviter} invited you to join {where}.",
            "Choose your name and a password to get started. This invitation is valid for 7 days.",
        ],
        new EmailAction("Accept invitation", links.Invite(token)),
        "If you weren't expecting this, you can ignore this email.");
        await outbox.EnqueueAsync($"invite:{invite.Id}:{invite.TokenHash[..16]}", email, content, ct);

        await db.SaveChangesAsync(ct);
        return new InviteResult(InviteOutcome.Invited, email);
    }

    /// <summary>No second account: add the existing user to the board and tell them.</summary>
    private async Task<InviteResult> AddExistingUserAsync(User user, Guid? boardId, string? boardName, BoardRole? role,
        string inviter, CancellationToken ct)
    {
        if (boardId is null || role is null)
            throw new ConflictException("USER_EXISTS", "This person already has an account.");
        if (await db.BoardMembers.AnyAsync(m => m.BoardId == boardId && m.UserId == user.Id, ct))
            throw new ConflictException("ALREADY_MEMBER", "This person is already on this board.");

        db.BoardMembers.Add(new BoardMember { BoardId = boardId.Value, UserId = user.Id, Role = role.Value, AddedAt = time.GetUtcNow() });

        if (!user.IsDisabled)
        {
            var content = EmailTemplate.Render(Branding.WorkspaceName, $"You were added to {boardName}",
                [$"{inviter} added you to the {boardName} board."],
                new EmailAction("Open the board", links.Home()));
            await outbox.EnqueueAsync($"board-added:{boardId}:{user.Id}:{time.GetUtcNow().ToUnixTimeSeconds()}", user.Email!, content, ct);
        }

        await db.SaveChangesAsync(ct);
        return new InviteResult(InviteOutcome.AddedToBoard, user.Email!);
    }

    /// <summary>For the accept page. Unknown, expired, replaced and used tokens all look the same.</summary>
    public async Task<InviteDetails> LookupAsync(string token, CancellationToken ct)
    {
        var invite = await FindOpenAsync(token, ct);
        var boards = await db.Invites
            .Where(i => i.NormalizedEmail == invite.NormalizedEmail && i.AcceptedAt == null && i.ExpiresAt > time.GetUtcNow() && i.Board != null)
            .Select(i => i.Board!.Name).OrderBy(n => n).ToListAsync(ct);
        return new InviteDetails(invite.Email, Branding.WorkspaceName, boards);
    }

    /// <summary>Creates the account, applies every open invite for this email, returns the new user id.</summary>
    public async Task<Guid> AcceptAsync(string token, string displayName, string password, CancellationToken ct)
    {
        var invite = await FindOpenAsync(token, ct);
        PasswordRules.Validate(password);
        displayName = displayName.Trim();
        if (displayName.Length is 0 or > 100)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["displayName"] = ["Use 1 to 100 characters."] });

        if (await db.Users.AnyAsync(u => u.NormalizedEmail == invite.NormalizedEmail, ct))
            throw new ConflictException("USER_EXISTS", "This email already has an account. Sign in instead.");

        var now = time.GetUtcNow();
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = invite.Email,
            NormalizedUserName = invite.NormalizedEmail,
            Email = invite.Email,
            NormalizedEmail = invite.NormalizedEmail,
            EmailConfirmed = true, // they proved it by opening the link
            SecurityStamp = Guid.NewGuid().ToString("N"),
            DisplayName = displayName,
            CreatedAt = now,
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);

        var open = await db.Invites
            .Where(i => i.NormalizedEmail == invite.NormalizedEmail && i.AcceptedAt == null && i.ExpiresAt > now)
            .ToListAsync(ct);
        foreach (var i in open)
        {
            i.AcceptedAt = now;
            if (i.BoardId is { } boardId && i.BoardRole is { } role)
                db.BoardMembers.Add(new BoardMember { BoardId = boardId, UserId = user.Id, Role = role, AddedAt = now });
        }

        await db.SaveChangesAsync(ct);
        return user.Id;
    }

    private async Task<Invite> FindOpenAsync(string token, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        return await db.Invites.AsNoTracking().SingleOrDefaultAsync(
                   i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > time.GetUtcNow(), ct)
               ?? throw new ValidationException("INVITE_INVALID", "This invitation link is invalid or has expired. Ask for a new one.");
    }
}
