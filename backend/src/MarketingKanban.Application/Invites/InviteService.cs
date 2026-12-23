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
    Branding branding,
    SignInSettings signIn,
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
        Boards.BoardMemberService.EnsureDefined(role);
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

        var brand = await branding.GetAsync(ct);
        var where = boardName is null ? brand.Name : $"the {boardName} board in {brand.Name}";
        var content = EmailTemplate.Render(brand, $"{inviter} invited you to {brand.Name}",
        [
            $"{inviter} invited you to join {where}.",
            signIn.IsGoogle
                ? $"Continue with the Google account of {email} to get started. This invitation is valid for 7 days."
                : "Choose your name and a password to get started. This invitation is valid for 7 days.",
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
            var content = EmailTemplate.Render(await branding.GetAsync(ct), $"You were added to {boardName}",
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
        return new InviteDetails(invite.Email, (await branding.GetAsync(ct)).Name, boards);
    }

    /// <summary>Creates the account, applies every open invite for this email, returns the new user id.</summary>
    public async Task<Guid> AcceptAsync(string token, string displayName, string password, CancellationToken ct)
    {
        var invite = await FindOpenAsync(token, ct);
        PasswordRules.Validate(password);
        displayName = displayName.Trim();
        if (displayName.Length is 0 or > AccountService.MaxDisplayNameLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["displayName"] = ["Use 1 to 100 characters."] });

        return await CreateAccountAsync(invite, displayName, password, null, ct);
    }

    /// <summary>
    /// The same with a Google account instead of a name and password (#200). It must be the invited address, so a
    /// forwarded invitation doesn't let someone else in.
    /// </summary>
    public async Task<Guid> AcceptWithGoogleAsync(string token, GoogleIdentity google, CancellationToken ct)
    {
        var invite = await FindOpenAsync(token, ct);
        GoogleSignInService.EnsureAddress(google, invite.NormalizedEmail);
        if (await GoogleInUseAsync(google, ct))
            throw GoogleSignInService.AccountInUse();
        return await CreateAccountAsync(invite, NameFrom(google, invite.Email), null, google, ct);
    }

    /// <summary>Google's name, or the part before the @ without one. People change it in their profile.</summary>
    private static string NameFrom(GoogleIdentity google, string email)
    {
        var name = string.IsNullOrWhiteSpace(google.Name) ? email.Split('@')[0] : google.Name.Trim();
        if (name.Length <= AccountService.MaxDisplayNameLength)
            return name;
        var end = AccountService.MaxDisplayNameLength;
        return name[..(char.IsHighSurrogate(name[end - 1]) ? end - 1 : end)].TrimEnd(); // never half an emoji
    }

    private Task<bool> GoogleInUseAsync(GoogleIdentity google, CancellationToken ct) =>
        db.UserLogins.AsNoTracking().AnyAsync(l => l.LoginProvider == GoogleSignInService.Provider && l.ProviderKey == google.Subject, ct);

    private async Task<Guid> CreateAccountAsync(Invite invite, string displayName, string? password, GoogleIdentity? google, CancellationToken ct)
    {
        var userExists = new ConflictException("USER_EXISTS", "This email already has an account. Sign in instead.");
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == invite.NormalizedEmail, ct))
            throw userExists;

        var now = time.GetUtcNow();
        // Every open invite of this email (other boards too) is accepted together.
        var ids = await db.Invites
            .Where(i => i.NormalizedEmail == invite.NormalizedEmail && i.AcceptedAt == null && i.ExpiresAt > now)
            .Select(i => i.Id).ToListAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Atomic claim of all of them in one statement: of two concurrent accepts (a double click, or
        // two invite mails opened at once) one gets every row, the other waits and then gets none.
        // Claiming one invite at a time would let two requests lock each other's rows (deadlock).
        var claimed = await db.Invites.Where(i => ids.Contains(i.Id) && i.AcceptedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now), ct);
        if (claimed != ids.Count || !ids.Contains(invite.Id))
            throw InviteInvalid();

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
        if (password is not null)
            user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        if (google is not null)
            db.UserLogins.Add(GoogleSignInService.LoginOf(user.Id, google));

        var boards = await db.Invites.AsNoTracking().Where(i => ids.Contains(i.Id) && i.BoardId != null)
            .Select(i => new { BoardId = i.BoardId!.Value, i.BoardRole }).ToListAsync(ct);
        foreach (var b in boards)
            db.BoardMembers.Add(new BoardMember { BoardId = b.BoardId, UserId = user.Id, Role = b.BoardRole!.Value, AddedAt = now });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two invites for one email accepted at the same moment: the unique email index let one win.
            if (await EmailTakenAsync(invite.NormalizedEmail))
                throw userExists;
            if (google is not null && await GoogleInUseAsync(google, CancellationToken.None))
                throw GoogleSignInService.AccountInUse();
            throw;
        }
        await tx.CommitAsync(ct);
        return user.Id;
    }

    /// <summary>Checked outside the failed transaction, which can't run queries anymore.</summary>
    private async Task<bool> EmailTakenAsync(string normalizedEmail)
    {
        await db.Database.RollbackTransactionAsync();
        return await db.Users.AsNoTracking().AnyAsync(u => u.NormalizedEmail == normalizedEmail);
    }

    private async Task<Invite> FindOpenAsync(string token, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(token);
        return await db.Invites.AsNoTracking().SingleOrDefaultAsync(
                   i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > time.GetUtcNow(), ct)
               ?? throw InviteInvalid();
    }

    private static ValidationException InviteInvalid() =>
        new("INVITE_INVALID", "This invitation link is invalid or has expired. Ask for a new one.");
}
