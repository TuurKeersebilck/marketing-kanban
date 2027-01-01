using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Email;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MarketingKanban.Application.Invites;

public enum InviteOutcome
{
    /// <summary>An invite email went out (new or replaced token).</summary>
    Invited,
    /// <summary>The email already had an account: added to the board directly and notified.</summary>
    AddedToBoard,
}

public sealed record InviteResult(InviteOutcome Outcome, string Email);

public sealed record InviteDetails(string Email, string WorkspaceName, WorkspaceRole WorkspaceRole, IReadOnlyList<string> Boards);

public sealed record InviteBoardInput(Guid BoardId, BoardRole Role);

public sealed record InviteBoardDto(Guid BoardId, string Name, BoardRole Role);

/// <summary>An invite nobody has accepted yet, expired ones included (#199).</summary>
public sealed record OpenInviteDto(Guid Id, string Email, WorkspaceRole WorkspaceRole, IReadOnlyList<InviteBoardDto> Boards,
    Guid InvitedById, string InvitedBy, DateTimeOffset InvitedAt, DateTimeOffset ExpiresAt)
{
    /// <summary>Changes with the role and boards. Sent back with a change, so nobody overwrites what they haven't seen.</summary>
    public string Version => VersionOf(WorkspaceRole, Boards.Select(b => (b.BoardId, b.Role)));

    internal static string VersionOf(WorkspaceRole role, IEnumerable<(Guid BoardId, BoardRole Role)> boards) =>
        SecureTokens.Hash($"{role}|{string.Join('|', boards.OrderBy(b => b.BoardId).Select(b => $"{b.BoardId}:{b.Role}"))}")[..16];
}

/// <summary>What a Board Admin sees of one: only their own board, and not that there is more.</summary>
public sealed record BoardInviteDto(Guid Id, string Email, BoardRole Role, DateTimeOffset ExpiresAt);

public sealed class InviteService(
    IAppDbContext db,
    IAccessService access,
    ICurrentUser currentUser,
    EmailOutbox outbox,
    AppLinks links,
    IPasswordHasher<User> hasher,
    Branding branding,
    SignInSettings signIn,
    TimeProvider time,
    Activity.BoardLog log,
    IBoardEvents events)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>
    /// Workspace Admins: invite someone with their role and boards (#190). An open invite is never replaced silently.
    /// </summary>
    public async Task<InviteResult> InviteToWorkspaceAsync(string email, WorkspaceRole role, IReadOnlyList<InviteBoardInput> boards, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        email = email.Trim();
        var normalized = PasswordRules.Normalize(email);

        await using var tx = await LockToSendAsync(normalized, ct);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct))
            throw new ConflictException("USER_EXISTS", "This person already has an account.");
        var invite = await OpenInviteAsync(normalized, ct);
        if (invite is not null && invite.ExpiresAt > time.GetUtcNow())
            throw new ConflictException("ALREADY_INVITED", "This person is already invited.");

        invite ??= Add(normalized);
        invite.ByWorkspaceAdmin = true;
        await SetAccessAsync(invite, role, boards, ct);
        await SendAsync(invite, email, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new InviteResult(InviteOutcome.Invited, email);
    }

    /// <summary>
    /// Board Admins (and Workspace Admins): invite someone to this board with a role. On an open invite the board is
    /// added to what is there, which the caller isn't told.
    /// </summary>
    public async Task<InviteResult> InviteToBoardAsync(Guid boardId, string email, BoardRole role, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardInvite, boardId, ct);
        Boards.BoardMemberService.EnsureDefined(role);
        email = email.Trim();
        var normalized = PasswordRules.Normalize(email);

        await using var tx = await LockToSendAsync(normalized, ct);
        var result = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct) is { } existing
            ? await AddExistingUserAsync(existing, boardId, role, ct)
            : await InviteNewToBoardAsync(boardId, email, normalized, role, ct);
        await tx.CommitAsync(ct);
        if (result.Outcome == InviteOutcome.AddedToBoard)
            await events.BoardChangedAsync(boardId, ct); // open boards offer the new member at once (#219)
        return result;
    }

    private async Task<InviteResult> InviteNewToBoardAsync(Guid boardId, string email, string normalized, BoardRole role, CancellationToken ct)
    {
        var invite = await OpenInviteAsync(normalized, ct) ?? Add(normalized);
        var isOpen = invite.ExpiresAt > time.GetUtcNow();
        if (!isOpen)
        {
            // What an expired invite gave is over. A Board Admin must not bring it back to life, least of all an
            // admin role: it starts again with only this board.
            invite.ByWorkspaceAdmin = false;
            invite.WorkspaceRole = WorkspaceRole.Member;
            invite.Boards.RemoveAll(b => b.BoardId != boardId);
        }
        if (invite.Boards.Find(b => b.BoardId == boardId) is { } listed)
            listed.Role = role;
        else
            invite.Boards.Add(new InviteBoard { InviteId = invite.Id, BoardId = boardId, Role = role });

        await SendAsync(invite, isOpen ? invite.Email : email, ct); // to the address it was made for, not another spelling of it
        await db.SaveChangesAsync(ct);
        return new InviteResult(InviteOutcome.Invited, email);
    }

    /// <summary>Settings → Users: everyone who still has to accept. First whose time runs out first.</summary>
    public async Task<IReadOnlyList<OpenInviteDto>> ListAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        return await Details(db.Invites.Where(i => i.AcceptedAt == null)).ToListAsync(ct);
    }

    private IQueryable<OpenInviteDto> Details(IQueryable<Invite> invites) =>
        invites.AsNoTracking().OrderBy(i => i.ExpiresAt).ThenBy(i => i.Email).Select(i => new OpenInviteDto(
            i.Id, i.Email, i.WorkspaceRole,
            i.Boards.OrderBy(b => b.Board.Name).Select(b => new InviteBoardDto(b.BoardId, b.Board.Name, b.Role)).ToList(),
            i.InvitedByUserId, db.Users.Where(u => u.Id == i.InvitedByUserId).Select(u => u.DisplayName).Single(), i.CreatedAt, i.ExpiresAt));

    /// <summary>Other rights on the same invite: the link and the time left stay, and no mail goes out.</summary>
    public async Task<OpenInviteDto> ChangeAsync(Guid id, string version, WorkspaceRole role, IReadOnlyList<InviteBoardInput> boards, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        await using var tx = await LockAsync(id, ct);
        var invite = await OpenInviteAsync(id, ct);
        // A Board Admin added or withdrew their board meanwhile: replacing the list would silently undo that.
        if (version != OpenInviteDto.VersionOf(invite.WorkspaceRole, invite.Boards.Select(b => (b.BoardId, b.Role))))
            throw new ConflictException("INVITE_CHANGED", "Someone changed this invitation in the meantime. Close this and open it again.");
        await SetAccessAsync(invite, role, boards, ct);
        invite.ByWorkspaceAdmin = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await Details(db.Invites.Where(i => i.Id == id)).SingleAsync(ct);
    }

    /// <summary>A new link and a new 7 days, with the same rights. Also for an expired invite.</summary>
    public async Task<OpenInviteDto> ResendAsync(Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        await using var tx = await LockToSendAsync(await AddressOfAsync(id, ct), ct);
        var invite = await OpenInviteAsync(id, ct);
        await SendAsync(invite, invite.Email, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await Details(db.Invites.Where(i => i.Id == id)).SingleAsync(ct);
    }

    /// <summary>The link stops working at once.</summary>
    public async Task WithdrawAsync(Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageUsers, ct);
        await using var tx = await LockAsync(id, ct);
        db.Invites.Remove(await OpenInviteAsync(id, ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Every invite this person sent that still works, for an admin who disables them and chose so (#233). Inside the
    /// caller's transaction, which also checked the permission and disabled them first. One that someone else sent again is theirs now, and stays.
    /// </summary>
    internal async Task WithdrawSentByAsync(Guid userId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var sent = db.Invites.Where(i => i.InvitedByUserId == userId && i.AcceptedAt == null && i.ExpiresAt > now);
        var addresses = await LockAddressesAsync(sent, ct);
        // Asked again under the locks: one accepted in the meantime is an account now.
        await sent.Where(i => addresses.Contains(i.NormalizedEmail)).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// For erasing someone (#240): waits for whoever is accepting an invite of theirs, which writes down who sent it. One
    /// accepted after that reads the name under the same lock, so it finds the new one. Inside the caller's transaction.
    /// </summary>
    internal Task LockSentByAsync(Guid userId, CancellationToken ct) =>
        LockAddressesAsync(db.Invites.Where(i => i.InvitedByUserId == userId && i.AcceptedAt == null), ct);

    /// <summary>In one order, so two admins doing this at once wait for each other instead of deadlocking.</summary>
    private async Task<List<string>> LockAddressesAsync(IQueryable<Invite> sent, CancellationToken ct)
    {
        var addresses = await sent.OrderBy(i => i.NormalizedEmail).Select(i => i.NormalizedEmail).ToListAsync(ct);
        foreach (var address in addresses)
            await LockAddressAsync(address, ct);
        return addresses;
    }

    /// <summary>How long an invite nobody accepted is kept after it expired, to send it again (#240).</summary>
    public static readonly TimeSpan KeepExpiredFor = TimeSpan.FromDays(30);

    /// <summary>
    /// Removes what nobody accepted, <see cref="KeepExpiredFor"/> after it expired: the address of someone who may never
    /// have used the app (#240). Under the lock per address, so one that is sent again or gets another board at this moment
    /// isn't taken away under it. Returns how many.
    /// </summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - KeepExpiredFor;
        var old = db.Invites.Where(i => i.AcceptedAt == null && i.ExpiresAt < cutoff);
        var removed = 0;
        foreach (var address in await old.Select(i => i.NormalizedEmail).ToListAsync(ct))
        {
            await using var tx = await LockAsync(address, ct);
            removed += await old.Where(i => i.NormalizedEmail == address).ExecuteDeleteAsync(ct); // asked again under the lock
            await tx.CommitAsync(ct);
        }
        return removed;
    }

    /// <summary>Board settings → Members: who was invited to this board and hasn't accepted.</summary>
    public async Task<IReadOnlyList<BoardInviteDto>> ListForBoardAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardInvite, boardId, ct);
        return await db.Invites.AsNoTracking().Where(i => i.AcceptedAt == null)
            .SelectMany(i => i.Boards.Where(b => b.BoardId == boardId), (i, b) => new { i.Id, i.Email, b.Role, i.ExpiresAt })
            .OrderBy(x => x.ExpiresAt).ThenBy(x => x.Email)
            .Select(x => new BoardInviteDto(x.Id, x.Email, x.Role, x.ExpiresAt)).ToListAsync(ct);
    }

    /// <summary>Takes this board off the invite. The invite itself goes too when it was only about boards and none is left.</summary>
    public async Task WithdrawFromBoardAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardInvite, boardId, ct);
        await using var tx = await LockAsync(id, ct);
        var invite = await OpenInviteAsync(id, ct);
        // An invite for another board only looks the same as one that doesn't exist.
        if (invite.Boards.RemoveAll(b => b.BoardId == boardId) == 0)
            throw InviteNotFound();
        if (invite.Boards.Count == 0 && !invite.ByWorkspaceAdmin)
            db.Invites.Remove(invite);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static NotFoundException InviteNotFound() =>
        new("INVITE_NOT_FOUND", "This invitation isn't open anymore: it was accepted or withdrawn.");

    private async Task<IDbContextTransaction> LockAsync(Guid id, CancellationToken ct) => await LockAsync(await AddressOfAsync(id, ct), ct);

    private async Task<string> AddressOfAsync(Guid id, CancellationToken ct) =>
        await db.Invites.Where(i => i.Id == id).Select(i => i.NormalizedEmail).SingleOrDefaultAsync(ct) ?? throw InviteNotFound();

    /// <summary>Read under the lock, so not one that was just accepted or withdrawn.</summary>
    private async Task<Invite> OpenInviteAsync(Guid id, CancellationToken ct) =>
        await db.Invites.Include(i => i.Boards).SingleOrDefaultAsync(i => i.Id == id && i.AcceptedAt == null, ct) ?? throw InviteNotFound();

    /// <summary>
    /// One at a time per email address, until the transaction ends: two boards inviting the same person, or an invite
    /// changing while it is accepted, wait for each other instead of overwriting.
    /// </summary>
    private async Task<IDbContextTransaction> LockAsync(string normalizedEmail, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAddressAsync(normalizedEmail, ct);
        return tx;
    }

    /// <summary>
    /// The same, for a caller who sends an invite. Holds on to their own account first, so someone who is being disabled
    /// at this moment (#233) either has this invite withdrawn too, or can't send it anymore. In this order: disabling
    /// takes the account first and then the addresses.
    /// </summary>
    private async Task<IDbContextTransaction> LockToSendAsync(string normalizedEmail, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        var enabled = await db.Database.SqlQuery<Guid>(
            $"""SELECT "Id" AS "Value" FROM "Users" WHERE "Id" = {currentUser.UserId} AND NOT "IsDisabled" FOR SHARE""").ToListAsync(ct);
        if (enabled.Count == 0)
        {
            await tx.DisposeAsync();
            throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        }
        await LockAddressAsync(normalizedEmail, ct);
        return tx;
    }

    internal Task LockAddressAsync(string normalizedEmail, CancellationToken ct)
    {
        var key = "invite:" + normalizedEmail;
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>The one not yet accepted invite of this address, expired or not.</summary>
    private Task<Invite?> OpenInviteAsync(string normalizedEmail, CancellationToken ct) =>
        db.Invites.Include(i => i.Boards).SingleOrDefaultAsync(i => i.NormalizedEmail == normalizedEmail && i.AcceptedAt == null, ct);

    private Invite Add(string normalizedEmail)
    {
        var invite = new Invite { Id = Guid.NewGuid(), NormalizedEmail = normalizedEmail };
        db.Invites.Add(invite);
        return invite;
    }

    private async Task SetAccessAsync(Invite invite, WorkspaceRole role, IReadOnlyList<InviteBoardInput> boards, CancellationToken ct)
    {
        if (!Enum.IsDefined(role))
            throw Invalid("workspaceRole", "Choose Admin or Member.");
        foreach (var b in boards)
            Boards.BoardMemberService.EnsureDefined(b.Role);
        var wanted = SeesEveryBoard(role) ? [] : boards;
        var ids = wanted.Select(b => b.BoardId).Distinct().ToList();
        if (ids.Count != wanted.Count || await db.Boards.CountAsync(b => ids.Contains(b.Id), ct) != ids.Count)
            throw Invalid("boards", "One of these boards doesn't exist anymore. Reload the page.");

        invite.WorkspaceRole = role;
        invite.Boards.RemoveAll(b => !ids.Contains(b.BoardId));
        foreach (var b in wanted)
        {
            if (invite.Boards.Find(x => x.BoardId == b.BoardId) is { } listed)
                listed.Role = b.Role;
            else
                invite.Boards.Add(new InviteBoard { InviteId = invite.Id, BoardId = b.BoardId, Role = b.Role });
        }
    }

    /// <summary>Such a role (Workspace Admin) needs no place on a board.</summary>
    private static bool SeesEveryBoard(WorkspaceRole role) => RolePermissions.Grants(role, null, Permission.BoardView);

    private static ValidationException Invalid(string field, string message) =>
        new("VALIDATION_FAILED", "Some fields are invalid.", new Dictionary<string, string[]> { [field] = [message] });

    /// <summary>A new link by mail, and 7 days again. The older link stops working.</summary>
    private async Task SendAsync(Invite invite, string email, CancellationToken ct)
    {
        var token = SecureTokens.Create();
        var now = time.GetUtcNow();
        invite.Email = email;
        invite.InvitedByUserId = currentUser.UserId!.Value;
        invite.TokenHash = SecureTokens.Hash(token);
        invite.CreatedAt = now;
        invite.ExpiresAt = now + Lifetime;

        var brand = await branding.GetAsync(ct);
        var inviter = await InviterNameAsync(ct);
        var ids = invite.Boards.Select(b => b.BoardId).ToList();
        var boards = await db.Boards.Where(b => ids.Contains(b.Id)).OrderBy(b => b.Name).Select(b => b.Name).ToListAsync(ct);
        string[] gives = SeesEveryBoard(invite.WorkspaceRole) ? ["You will be a Workspace Admin: you can open and manage every board."]
            : boards.Count > 0 ? [$"You get access to {AndList(boards)}."] : [];
        var content = EmailTemplate.Render(brand, $"{inviter} invited you to {brand.Name}",
        [
            $"{inviter} invited you to join {brand.Name}.",
            .. gives,
            signIn.HasGoogle
                ? $"Choose a name and password to get started, or continue with the Google account of {email}. This invitation is valid for 7 days."
                : "Choose your name and a password to get started. This invitation is valid for 7 days.",
        ],
        new EmailAction("Accept invitation", links.Invite(token)),
        "If you weren't expecting this, you can ignore this email.",
        await LegalLinksAsync(ct));
        await outbox.EnqueueAsync($"invite:{invite.Id}:{invite.TokenHash[..16]}", email, content, ct);
    }

    /// <summary>The privacy notice and terms, when there are any (#239): the first this person hears from us.</summary>
    private async Task<List<EmailAction>> LegalLinksAsync(CancellationToken ct)
    {
        var kinds = await db.LegalTexts.OrderBy(t => t.Kind).Select(t => t.Kind).ToListAsync(ct);
        return kinds.ConvertAll(k => k == LegalTextKind.Privacy
            ? new EmailAction("Privacy notice", links.PrivacyNotice())
            : new EmailAction("Terms of use", links.Terms()));
    }

    private static string AndList(List<string> names) =>
        names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    private Task<string> InviterNameAsync(CancellationToken ct) =>
        db.Users.Where(u => u.Id == currentUser.UserId).Select(u => u.DisplayName).SingleAsync(ct);

    /// <summary>No second account: add the existing user to the board and tell them.</summary>
    private async Task<InviteResult> AddExistingUserAsync(User user, Guid boardId, BoardRole role, CancellationToken ct)
    {
        if (await db.BoardMembers.AnyAsync(m => m.BoardId == boardId && m.UserId == user.Id, ct))
            throw new ConflictException("ALREADY_MEMBER", "This person is already on this board.");

        var boardName = await db.Boards.Where(b => b.Id == boardId).Select(b => b.Name).SingleAsync(ct);
        await AddMemberAsync(user, boardId, boardName, role, ct);
        await db.SaveChangesAsync(ct);
        return new InviteResult(InviteOutcome.AddedToBoard, user.Email!);
    }

    /// <summary>Puts someone with an account on a board, and tells them by email. The caller has checked everything, and saves.</summary>
    internal async Task AddMemberAsync(User user, Guid boardId, string boardName, BoardRole role, CancellationToken ct)
    {
        db.BoardMembers.Add(new BoardMember { BoardId = boardId, UserId = user.Id, Role = role, AddedAt = time.GetUtcNow() });
        log.Add(boardId, BoardSubject.Member, BoardAction.Added, user.DisplayName, newValue: role.ToString(), personId: user.Id);

        if (!user.IsDisabled)
        {
            var inviter = await InviterNameAsync(ct);
            var content = EmailTemplate.Render(await branding.GetAsync(ct), $"You were added to {boardName}",
                [$"{inviter} added you to the {boardName} board."],
                new EmailAction("Open the board", links.Home()));
            await outbox.EnqueueAsync($"board-added:{boardId}:{user.Id}:{time.GetUtcNow().ToUnixTimeSeconds()}", user.Email!, content, ct);
        }
    }

    /// <summary>For the accept page. Unknown, expired, replaced and used tokens all look the same.</summary>
    public async Task<InviteDetails> LookupAsync(string token, CancellationToken ct)
    {
        var invite = await FindOpenAsync(token, ct);
        var boards = await db.InviteBoards.Where(b => b.InviteId == invite.Id).Select(b => b.Board.Name).OrderBy(n => n).ToListAsync(ct);
        return new InviteDetails(invite.Email, (await branding.GetAsync(ct)).Name, invite.WorkspaceRole, boards);
    }

    /// <summary>Creates the account with the invite's role and boards, returns the new user id.</summary>
    public async Task<ProvenUser> AcceptAsync(string token, string displayName, string password, CancellationToken ct)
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
    /// The same with a Google account instead of a name and password (#200). It must be the invited address.
    /// </summary>
    public async Task<ProvenUser> AcceptWithGoogleAsync(string token, GoogleIdentity google, CancellationToken ct)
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

    private async Task<ProvenUser> CreateAccountAsync(Invite invite, string displayName, string? password, GoogleIdentity? google, CancellationToken ct)
    {
        var userExists = new ConflictException("USER_EXISTS", "This email already has an account. Sign in instead.");
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == invite.NormalizedEmail, ct))
            throw userExists;

        var now = time.GetUtcNow();
        await using var tx = await LockAsync(invite.NormalizedEmail, ct);
        // Claimed by its token, so of two accepts at once (a double click) one wins, and a link that was replaced or
        // used while the person filled in the page doesn't count anymore.
        var claimed = await db.Invites.Where(i => i.Id == invite.Id && i.TokenHash == invite.TokenHash && i.AcceptedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.AcceptedAt, now), ct);
        if (claimed != 1)
            throw InviteInvalid();
        // Read again under the lock: it may have changed since the page asked for it.
        var (workspaceRole, inviterId, inviter) = await db.Invites.Where(i => i.Id == invite.Id)
            .Select(i => new ValueTuple<WorkspaceRole, Guid, string?>(i.WorkspaceRole, i.InvitedByUserId,
                db.Users.Where(u => u.Id == i.InvitedByUserId).Select(u => u.DisplayName).FirstOrDefault()))
            .SingleAsync(ct);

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
            WorkspaceRole = workspaceRole,
            CreatedAt = now,
        };
        if (password is not null)
            user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        if (google is not null)
            db.UserLogins.Add(GoogleSignInService.LoginOf(user.Id, google));

        // Hold on to the boards until the end: one deleted at this moment would otherwise fail the whole accept. The same
        // lock adding a member takes, so accepts don't wait for each other.
        var boardIds = await db.Database.SqlQuery<Guid>($"""
            SELECT b."Id" AS "Value" FROM "Boards" b JOIN "InviteBoards" i ON i."BoardId" = b."Id"
            WHERE i."InviteId" = {invite.Id} FOR KEY SHARE OF b
            """).ToListAsync(ct);
        var boards = await db.InviteBoards.AsNoTracking().Where(b => b.InviteId == invite.Id && boardIds.Contains(b.BoardId)).ToListAsync(ct);
        foreach (var b in boards)
        {
            db.BoardMembers.Add(new BoardMember { BoardId = b.BoardId, UserId = user.Id, Role = b.Role, AddedAt = now });
            log.Add(b.BoardId, BoardSubject.Member, BoardAction.Joined, displayName, inviter, b.Role.ToString(), actorId: user.Id,
                personId: user.Id, oldPeople: [inviterId]);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // An account made some other way at the same moment: the unique email index let one win.
            if (await EmailTakenAsync(invite.NormalizedEmail))
                throw userExists;
            if (google is not null && await GoogleInUseAsync(google, CancellationToken.None))
                throw GoogleSignInService.AccountInUse();
            throw;
        }
        await tx.CommitAsync(ct);
        // Open boards offer the new member at once (#219); a Workspace Admin can be assigned on every board.
        var seen = RolePermissions.Grants(workspaceRole, null, Permission.BoardView)
            ? await db.Boards.Select(b => b.Id).ToListAsync(CancellationToken.None)
            : boards.Select(b => b.BoardId).ToList();
        foreach (var id in seen)
            await events.BoardChangedAsync(id, CancellationToken.None);
        return new ProvenUser(user.Id, user.SecurityStamp);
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
