using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Invites;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Auth;

/// <summary>What Google says about the person, from a validated ID token.</summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? Name);

/// <summary>
/// Turns a proven Google identity into one of our users (#200). Google says who someone is; an invite or an
/// existing account decides whether they get in. Accounts are tied to Google's subject, never to the email
/// address, which can change hands: connecting one always needs a one-time link sent to that mailbox.
/// </summary>
public sealed class GoogleSignInService(
    IAppDbContext db,
    InviteService invites,
    PasswordResetService links,
    Realtime.IBoardEvents events,
    TimeProvider time)
{
    public const string Provider = "Google";

    /// <summary>The user this Google account is connected to. Everyone else is told what to do, and nothing is created.</summary>
    public async Task<ProvenUser> SignInAsync(GoogleIdentity google, CancellationToken ct)
    {
        var user = await db.UserLogins.Where(l => l.LoginProvider == Provider && l.ProviderKey == google.Subject)
            .Join(db.Users, l => l.UserId, u => u.Id, (_, u) => new { u.Id, u.SecurityStamp, u.IsDisabled })
            .SingleOrDefaultAsync(ct);
        if (user is { IsDisabled: false })
            return new ProvenUser(user.Id, user.SecurityStamp);

        // Said only to someone Google confirms has this address, so it reveals nothing about other people's.
        if (user is null && google.EmailVerified)
        {
            var normalized = PasswordRules.Normalize(google.Email);
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized && !u.IsDisabled, ct))
                throw NotConnected();
            var now = time.GetUtcNow();
            if (await db.Invites.AnyAsync(i => i.NormalizedEmail == normalized && i.AcceptedAt == null && i.ExpiresAt > now, ct))
                throw new ForbiddenException("INVITE_LINK_NEEDED", "Open the link in your invitation email first.");
        }
        throw new ForbiddenException("GOOGLE_NO_ACCESS", "You don't have access yet. Ask an admin to invite you.");
    }

    /// <summary>Creates the account an invite is for. The Google address must be the invited one.</summary>
    public Task<ProvenUser> AcceptInviteAsync(string token, GoogleIdentity google, CancellationToken ct) =>
        invites.AcceptWithGoogleAsync(token, google, ct);

    /// <summary>
    /// Connects an existing account, through the link from <see cref="PasswordResetService.RequestAsync"/>. Works
    /// like a password reset: it replaces the previous way in and ends every session.
    /// </summary>
    public async Task<ProvenUser> ConnectAsync(string token, GoogleIdentity google, CancellationToken ct)
    {
        var userId = await links.FindOpenAsync(token, ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && !u.IsDisabled, ct) ?? throw PasswordResetService.ConnectLinkInvalid();
        // Before the link is used up, so choosing the right account next still works.
        EnsureAddress(google, user.NormalizedEmail!);
        if (await db.UserLogins.AnyAsync(l => l.LoginProvider == Provider && l.ProviderKey == google.Subject && l.UserId != userId, ct))
            throw AccountInUse();

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await links.ClaimAsync(token, now, ct))
            throw PasswordResetService.ConnectLinkInvalid();
        if (!await db.HoldAccountAsync(userId, ct))
            throw PasswordResetService.ConnectLinkInvalid(); // disabled just now
        await db.UserLogins.Where(l => l.LoginProvider == Provider && l.UserId == userId).ExecuteDeleteAsync(ct);
        db.UserLogins.Add(LoginOf(userId, google));
        user.PasswordHash = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.UserSessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);
        await db.EndOtherAccessAsync(userId, now, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            throw AccountInUse(); // connected to someone else at the same moment
        }
        await tx.CommitAsync(ct);
        await events.SessionsEndedAsync(userId, CancellationToken.None);
        return new ProvenUser(userId, user.SecurityStamp);
    }

    internal static IdentityUserLogin<Guid> LoginOf(Guid userId, GoogleIdentity google) => new()
    {
        LoginProvider = Provider, ProviderKey = google.Subject, ProviderDisplayName = Provider, UserId = userId,
    };

    internal static void EnsureAddress(GoogleIdentity google, string normalizedEmail)
    {
        if (!google.EmailVerified || PasswordRules.Normalize(google.Email) != normalizedEmail)
            throw new ValidationException("GOOGLE_ACCOUNT_MISMATCH", "This link is for another email address than the Google account you chose.");
    }

    /// <summary>Also when a new password replaced the connection just now.</summary>
    public static ForbiddenException NotConnected() => new("GOOGLE_NOT_CONNECTED", "Your account isn't connected to this Google account.");

    internal static ConflictException AccountInUse() =>
        new("GOOGLE_ACCOUNT_IN_USE", "This Google account is already connected to someone else here.");
}
