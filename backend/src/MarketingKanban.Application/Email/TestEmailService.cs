using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Email;

public sealed record TestEmailQueued(string To);

/// <summary>Lets a workspace admin check the SMTP settings: queues a test mail to themselves.</summary>
public sealed class TestEmailService(IAppDbContext db, IAccessService access, ICurrentUser currentUser,
    EmailOutbox outbox, IEmailSender sender)
{
    /// <summary>Until workspace settings (#11) store a name.</summary>
    public const string WorkspaceName = "Marketing Kanban";

    public async Task<TestEmailQueued> SendToSelfAsync(CancellationToken cancellationToken)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, cancellationToken);

        if (!sender.IsConfigured)
            throw new ConflictException("SMTP_NOT_CONFIGURED", "Email isn't set up yet: set the SMTP_* variables on the server.");

        var userId = currentUser.UserId!.Value;
        var email = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync(cancellationToken)
            ?? throw new ConflictException("NO_EMAIL", "Your account has no email address.");

        var content = EmailTemplate.Render(WorkspaceName, "Test email",
        [
            "This is a test email. If you can read it, email from this workspace works.",
        ]);
        // A fresh key per click: every test is a new mail, never deduplicated away.
        await outbox.EnqueueAsync($"test:{Guid.NewGuid()}", email, content, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return new TestEmailQueued(email);
    }
}
