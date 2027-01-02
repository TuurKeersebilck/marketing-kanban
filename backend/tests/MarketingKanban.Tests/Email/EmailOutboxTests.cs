using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Email;

/// <summary>Records sends; fails while <see cref="FailuresLeft"/> > 0 (an SMTP outage).</summary>
public sealed class FakeEmailSender : IEmailSender
{
    public bool IsConfigured { get; set; } = true;
    public int FailuresLeft { get; set; }
    /// <summary>Failures are permanent (bad address, 5xx) instead of an outage.</summary>
    public bool Permanent { get; set; }
    public List<(string To, string Subject)> Sent { get; } = [];
    /// <summary>Both bodies of the last mail that was accepted.</summary>
    public (string Html, string Text) LastBody { get; private set; }

    public Task SendAsync(string to, string subject, string htmlBody, string textBody, CancellationToken cancellationToken)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            if (Permanent) throw new PermanentEmailFailure("Rejected by the mail server (550): no such user");
            throw new IOException("SMTP server unavailable");
        }
        Sent.Add((to, subject));
        LastBody = (htmlBody, textBody);
        return Task.CompletedTask;
    }
}

[Collection(DatabaseCollection.Name)]
public class EmailOutboxTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeEmailSender _sender = new();
    private static readonly EmailContent Content = EmailTemplate.Render("Workspace", "Hello", ["Hi there."]);

    private async Task QueueAsync(string key, string to = "a@example.test")
    {
        var db = NewContext();
        await new EmailOutbox(db, _time).EnqueueAsync(key, to, Content, default);
        await db.SaveChangesAsync();
    }

    private Task<int> PassAsync() =>
        new EmailOutboxProcessor(NewContext(), _sender, _time, NullLogger<EmailOutboxProcessor>.Instance).ProcessDueAsync(default);

    private Task<EmailMessage> Single() => NewContext().EmailMessages.SingleAsync();

    [Fact]
    public async Task Mail_to_a_disabled_account_is_skipped_not_sent()
    {
        await TestUsers.AddAsync(Db, "Gone@Example.test", disabled: true);
        await TestUsers.AddAsync(Db, "here@example.test");
        // Queued while the account was enabled, or by a feature that forgot to check: either way never sent.
        await QueueAsync("k1", "gone@example.TEST");
        await QueueAsync("k2", "here@example.test");

        Assert.Equal(1, await PassAsync());

        Assert.Equal([("here@example.test", "Hello")], _sender.Sent);
        var skipped = await NewContext().EmailMessages.SingleAsync(m => m.To == "gone@example.TEST");
        Assert.Equal(EmailStatus.Skipped, skipped.Status);
        Assert.Equal(0, skipped.Attempts);
        Assert.Equal("", skipped.HtmlBody); // no personal data or tokens kept
        Assert.Equal("", skipped.TextBody);
    }

    [Fact]
    public async Task A_skipped_mail_frees_its_dedupe_key_for_after_the_account_is_enabled()
    {
        var user = await TestUsers.AddAsync(Db, "bob@example.test", disabled: true);
        await QueueAsync("reminder:t1:bob", "bob@example.test");
        await PassAsync();

        await NewContext().Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDisabled, false));
        await QueueAsync("reminder:t1:bob", "bob@example.test");
        await PassAsync();

        Assert.Equal([("bob@example.test", "Hello")], _sender.Sent);
    }

    [Fact]
    public async Task Skipped_mail_is_deleted_after_the_retention_period()
    {
        await TestUsers.AddAsync(Db, "gone@example.test", disabled: true);
        await QueueAsync("k1", "gone@example.test");
        await PassAsync();

        _time.Advance(EmailOutboxProcessor.KeepFor + TimeSpan.FromMinutes(1));
        await PassAsync();

        Assert.False(await NewContext().EmailMessages.AnyAsync());
    }

    [Fact]
    public async Task Queued_mail_is_sent_on_the_next_pass()
    {
        await QueueAsync("k1");

        Assert.Equal(1, await PassAsync());

        Assert.Equal([("a@example.test", "Hello")], _sender.Sent);
        var message = await Single();
        Assert.Equal(EmailStatus.Sent, message.Status);
        Assert.Equal(1, message.Attempts);
        Assert.Equal(_time.GetUtcNow(), message.SentAt);
    }

    [Fact]
    public async Task A_sent_mail_keeps_who_what_and_when_but_not_its_text()
    {
        await QueueAsync("k1");

        await PassAsync();

        Assert.Equal((Content.Html, Content.Text), _sender.LastBody); // it went out complete
        var message = await Single();
        Assert.Equal(("", ""), (message.HtmlBody, message.TextBody)); // its links would be in every backup (#233)
        Assert.Equal(("a@example.test", "Hello"), (message.To, message.Subject));
        Assert.NotNull(message.SentAt);
    }

    [Fact]
    public async Task The_migration_clears_the_text_of_mail_sent_before_and_keeps_what_still_has_to_go_out()
    {
        await QueueAsync("sent");
        await QueueAsync("pending");
        await using var db = NewContext();
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync("BoardActivityLog");
        await db.EmailMessages.Where(m => m.DedupeKey == "sent").ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Sent).SetProperty(m => m.SentAt, _time.GetUtcNow()));

        await migrator.MigrateAsync();

        var mails = await NewContext().EmailMessages.ToDictionaryAsync(m => m.DedupeKey);
        Assert.Equal(("", "", "Hello"), (mails["sent"].HtmlBody, mails["sent"].TextBody, mails["sent"].Subject));
        Assert.Equal((Content.Html, Content.Text), (mails["pending"].HtmlBody, mails["pending"].TextBody));
        await PassAsync();
        Assert.Equal(Content.Text, _sender.LastBody.Text);
    }

    [Fact]
    public async Task The_same_dedupe_key_is_queued_once()
    {
        var db = NewContext();
        var outbox = new EmailOutbox(db, _time);
        Assert.True(await outbox.EnqueueAsync("invite:1", "a@example.test", Content, default));
        Assert.False(await outbox.EnqueueAsync("invite:1", "a@example.test", Content, default)); // same unit of work
        await db.SaveChangesAsync();
        await QueueAsync("invite:1"); // later request

        Assert.Equal(1, await NewContext().EmailMessages.CountAsync());
    }

    [Fact]
    public async Task The_database_refuses_a_concurrent_duplicate()
    {
        var first = NewContext();
        var second = NewContext();
        await new EmailOutbox(first, _time).EnqueueAsync("k", "a@example.test", Content, default);
        await new EmailOutbox(second, _time).EnqueueAsync("k", "a@example.test", Content, default);
        await first.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task Queued_but_never_saved_mail_is_not_sent()
    {
        // The caller's change rolled back: no SaveChanges, so the mail never existed.
        await new EmailOutbox(NewContext(), _time).EnqueueAsync("k", "a@example.test", Content, default);

        Assert.Equal(0, await PassAsync());
        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task An_outage_delays_mail_but_loses_none()
    {
        await QueueAsync("k");
        _sender.FailuresLeft = 3;

        await PassAsync();
        var afterFirst = await Single();
        Assert.Equal(EmailStatus.Pending, afterFirst.Status);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromMinutes(1), afterFirst.NextAttemptAt);
        Assert.Equal("SMTP server unavailable", afterFirst.LastError);

        // Not due yet: nothing happens.
        await PassAsync();
        Assert.Equal(1, (await Single()).Attempts);

        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromHours(8));
            await PassAsync();
        }

        var final = await Single();
        Assert.Equal(EmailStatus.Sent, final.Status);
        Assert.Equal(4, final.Attempts);
        Assert.Null(final.LastError);
        Assert.Single(_sender.Sent);
        Assert.Equal((Content.Html, Content.Text), _sender.LastBody); // kept until it was sent
    }

    [Fact]
    public void Backoff_grows_with_each_attempt()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), EmailOutboxProcessor.DelayAfter(1));
        Assert.Equal(TimeSpan.FromMinutes(5), EmailOutboxProcessor.DelayAfter(2));
        Assert.Equal(TimeSpan.FromHours(7), EmailOutboxProcessor.DelayAfter(EmailOutboxProcessor.MaxAttempts));
    }

    [Fact]
    public async Task A_permanent_failure_fails_at_once_and_drops_the_bodies()
    {
        await QueueAsync("k");
        _sender.Permanent = true;
        _sender.FailuresLeft = 1;

        await PassAsync();

        var message = await Single();
        Assert.Equal(EmailStatus.Failed, message.Status);
        Assert.Equal(1, message.Attempts);
        Assert.Equal("", message.HtmlBody);
        Assert.Equal("", message.TextBody);
        Assert.Equal("Hello", message.Subject); // enough left to see what failed
    }

    [Fact]
    public async Task Gives_up_after_the_maximum_attempts_and_keeps_the_row()
    {
        await QueueAsync("k");
        _sender.FailuresLeft = int.MaxValue;

        for (var i = 0; i < EmailOutboxProcessor.MaxAttempts + 2; i++)
        {
            await PassAsync();
            _time.Advance(TimeSpan.FromHours(8));
        }

        var message = await Single();
        Assert.Equal(EmailStatus.Failed, message.Status);
        Assert.Equal(EmailOutboxProcessor.MaxAttempts, message.Attempts);
        Assert.Equal("", message.HtmlBody);
    }

    [Fact]
    public async Task Without_smtp_settings_mail_waits_untouched()
    {
        await QueueAsync("k");
        _sender.IsConfigured = false;

        Assert.Equal(0, await PassAsync());

        var message = await Single();
        Assert.Equal(EmailStatus.Pending, message.Status);
        Assert.Equal(0, message.Attempts);
    }

    [Fact]
    public async Task Sent_and_failed_mail_is_deleted_after_30_days_even_without_smtp()
    {
        await QueueAsync("sent");
        await PassAsync();
        await QueueAsync("failed");
        await NewContext().EmailMessages.Where(m => m.DedupeKey == "failed")
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Failed));
        _time.Advance(TimeSpan.FromDays(29));
        await QueueAsync("pending");
        _sender.IsConfigured = false;

        _time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        await PassAsync();

        Assert.Equal("pending", (await Single()).DedupeKey);
    }

    [Fact]
    public async Task One_pass_sends_at_most_a_batch()
    {
        for (var i = 0; i < EmailOutboxProcessor.BatchSize + 5; i++)
            await QueueAsync($"k{i}");

        Assert.Equal(EmailOutboxProcessor.BatchSize, await PassAsync());
        Assert.Equal(5, await PassAsync());
    }
}

public class EmailTemplateTests
{
    [Fact]
    public void Text_is_encoded_so_user_input_cant_inject_markup()
    {
        var content = EmailTemplate.Render("Acme <b>", "Subject", ["Ticket <script>alert(1)</script> & co"],
            new EmailAction("Open \"it\"", "https://example.test/t?a=1&b=2"));

        Assert.DoesNotContain("<script>", content.Html);
        Assert.Contains("&lt;script&gt;", content.Html);
        Assert.Contains("Acme &lt;b&gt;", content.Html);
        Assert.Contains("href=\"https://example.test/t?a=1&amp;b=2\"", content.Html);
    }

    [Theory]
    [InlineData("/boards/MKT")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    public void Links_must_be_absolute_http_urls(string url)
    {
        Assert.Throws<ArgumentException>(() => EmailTemplate.Render("W", "S", ["p"], new EmailAction("Open", url)));
        Assert.Throws<ArgumentException>(() => EmailTemplate.Render(new EmailBranding("W", null), "S", ["p"], sections: [new EmailSection("T", [], url)]));
    }

    [Fact]
    public void Sections_are_encoded_and_in_both_versions()
    {
        var content = EmailTemplate.Render(new EmailBranding("Acme", null), "S", ["Two things:"], new EmailAction("Open", "https://example.test/"),
            sections: [new EmailSection("A <b>one</b>", ["x < y", "more"], "https://example.test/1?a=1&b=2"), new EmailSection("No link", [])]);

        Assert.Contains("<a href=\"https://example.test/1?a=1&amp;b=2\"", content.Html);
        Assert.Contains("A &lt;b&gt;one&lt;/b&gt;</a>", content.Html);
        Assert.Contains("x &lt; y", content.Html);
        Assert.DoesNotContain("<b>", content.Html);
        Assert.Contains("Two things:\n\nA <b>one</b>\n- x < y\n- more\nhttps://example.test/1?a=1&b=2\n\nNo link\n\nOpen: https://example.test/\n", content.Text);
    }

    [Fact]
    public void The_plain_text_version_has_the_same_content()
    {
        var content = EmailTemplate.Render("Acme", "Invite", ["You were invited."], new EmailAction("Accept", "https://example.test/a"));

        Assert.Contains("Acme", content.Text);
        Assert.Contains("You were invited.", content.Text);
        Assert.Contains("Accept: https://example.test/a", content.Text);
        Assert.DoesNotContain("<", content.Text);
    }
}
