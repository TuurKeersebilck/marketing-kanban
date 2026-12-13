using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using MarketingKanban.Tests.Infrastructure;

namespace MarketingKanban.Tests.Notifications;

[Collection(DatabaseCollection.Name)]
public class TicketNotifierTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private sealed class FixedUser(Guid id) : ICurrentUser
    {
        public Guid? UserId => id;
    }

    /// <summary>
    /// A comment or assignment on a ticket someone deleted at that moment: the caller's own check passed, the
    /// notifier finds nothing. That is the caller's 404, not a 500 (#129).
    /// </summary>
    [Fact]
    public async Task A_ticket_deleted_meanwhile_is_not_found()
    {
        var db = NewContext();
        var user = new FixedUser(Guid.NewGuid());
        var notifier = new TicketNotifier(db, user, TimeProvider.System,
            new NotificationPreferenceService(db, new AccessService(db, user), user), new InboxSignals());

        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            notifier.QueueAsync(Guid.NewGuid(), NotificationEvent.Commented, "commented", CancellationToken.None));

        Assert.Equal("TICKET_NOT_FOUND", error.Code);
    }
}
