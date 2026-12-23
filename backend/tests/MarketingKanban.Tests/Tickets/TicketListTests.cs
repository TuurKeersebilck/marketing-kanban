using System.Data.Common;
using System.Text.Json;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Infrastructure.Persistence;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Tickets;

/// <summary>#37: a board loads in a fixed number of queries, and the Archived tab comes in pages.</summary>
[Collection(DatabaseCollection.Name)]
public class TicketListTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    /// <summary>Counts the SQL commands EF sends, while counting is on.</summary>
    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;
        public volatile bool On;
        public int Count => _count;
        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (On)
                Interlocked.Increment(ref _count);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class Factory(string cs, CommandCounter counter) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(counter));
            });
        }
    }

    private readonly CommandCounter _counter = new();
    private Factory? _api;
    private HttpClient As(User user) => (_api ??= CreateApi(cs => new Factory(cs, _counter))).CreateClient().As(user.Id);

    private User _member = null!;
    private Board _board = null!;

    private async Task SetUpAsync()
    {
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _board = new Board { Id = Guid.NewGuid(), Name = "Social", Prefix = "SOC", CreatedAt = DateTimeOffset.UtcNow };
        foreach (var (name, category, position) in Column.Defaults)
            _board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        _board.Members.Add(new BoardMember { UserId = _member.Id, Role = BoardRole.Member, AddedAt = DateTimeOffset.UtcNow });
        var db = NewContext();
        db.Boards.Add(_board);
        await db.SaveChangesAsync();
    }

    /// <summary>Tickets numbered from <paramref name="from"/>, each with two assignees and two labels; archived ones a minute apart.</summary>
    private async Task AddTicketsAsync(int from, int count, bool archived)
    {
        var db = NewContext();
        var other = await TestUsers.AddAsync(NewContext(), $"other{from}@example.test");
        var labels = Enumerable.Range(0, 2).Select(i => new Label { Id = Guid.NewGuid(), BoardId = _board.Id, Name = $"L{from}-{i}", NormalizedName = $"l{from}-{i}", Color = LabelColor.Blue }).ToList();
        db.Labels.AddRange(labels);
        var column = _board.Columns.First().Id;
        var start = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        for (var n = from; n < from + count; n++)
        {
            var t = new Ticket
            {
                Id = Guid.NewGuid(), BoardId = _board.Id, ColumnId = column, Number = n, Title = $"Ticket {n}", Position = $"a{n:D6}",
                IsArchived = archived, ArchivedAt = archived ? start.AddMinutes(n) : null,
                CreatedById = _member.Id, ReporterId = _member.Id, CreatedAt = start, UpdatedAt = start,
            };
            db.Tickets.Add(t);
            db.TicketAssignees.AddRange(new TicketAssignee { TicketId = t.Id, UserId = _member.Id, AssignedAt = start },
                new TicketAssignee { TicketId = t.Id, UserId = other.Id, AssignedAt = start });
            db.TicketLabels.AddRange(labels.Select(l => new TicketLabel { TicketId = t.Id, LabelId = l.Id }));
        }
        await db.SaveChangesAsync();
    }

    private async Task<(int Commands, JsonElement Body)> CountedGet(string url)
    {
        var client = As(_member);
        await client.GetAsync(url); // warm: compiled queries, auth
        _counter.Reset();
        _counter.On = true;
        var r = await client.GetAsync(url);
        _counter.On = false;
        r.EnsureSuccessStatusCode();
        return (_counter.Count, JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement);
    }

    [Fact]
    public async Task A_board_loads_in_the_same_queries_however_many_tickets_it_has()
    {
        await SetUpAsync();
        await AddTicketsAsync(1, 3, archived: false);
        var (few, small) = await CountedGet($"/api/boards/{_board.Id}/tickets");
        await AddTicketsAsync(4, 60, archived: false);
        var (many, large) = await CountedGet($"/api/boards/{_board.Id}/tickets");

        Assert.Equal(3, small.GetArrayLength());
        Assert.Equal(63, large.GetArrayLength());
        Assert.Equal(few, many);
        Assert.True(many <= 6, $"{many} commands"); // the permission check plus the list, no query per ticket
        var first = large[0];
        Assert.Equal(2, first.GetProperty("assignees").GetArrayLength());
        Assert.Equal(2, first.GetProperty("labels").GetArrayLength());
    }

    [Fact]
    public async Task The_archived_tab_comes_in_pages_newest_first()
    {
        await SetUpAsync();
        await AddTicketsAsync(1, 130, archived: true);

        var (_, page1) = await CountedGet($"/api/boards/{_board.Id}/tickets?archived=true");
        Assert.Equal(100, page1.GetArrayLength());
        Assert.Equal(130, page1[0].GetProperty("number").GetInt32()); // most recently archived first
        var last = page1[99];
        Assert.Equal(31, last.GetProperty("number").GetInt32());
        Assert.Equal(2, last.GetProperty("labels").GetArrayLength());

        var before = Uri.EscapeDataString(last.GetProperty("archivedAt").GetString()!);
        var (_, page2) = await CountedGet(
            $"/api/boards/{_board.Id}/tickets?archived=true&beforeArchivedAt={before}&beforeNumber=31");
        Assert.Equal(Enumerable.Range(1, 30).Reverse(), page2.EnumerateArray().Select(t => t.GetProperty("number").GetInt32()));

        // A reload keeps what was loaded: up to the maximum in one request.
        var (_, again) = await CountedGet($"/api/boards/{_board.Id}/tickets?archived=true&limit=130");
        Assert.Equal(130, again.GetArrayLength());
    }

    [Theory]
    [InlineData("limit=5")]
    [InlineData("beforeNumber=3&beforeArchivedAt=2026-12-01T09:00:00Z")]
    public async Task The_board_list_has_no_pages(string query)
    {
        await SetUpAsync();
        // The whole board or a clear refusal, never a silently ignored parameter.
        var r = await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets?{query}");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=501")]
    [InlineData("beforeNumber=3")] // a cursor needs both parts
    [InlineData("beforeArchivedAt=2026-12-01T09:00:00Z")]
    public async Task A_bad_page_request_is_refused(string query)
    {
        await SetUpAsync();
        var r = await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets?archived=true&{query}");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }
}
