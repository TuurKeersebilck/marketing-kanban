using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MarketingKanban.Tests.Tickets;

[Collection(DatabaseCollection.Name)]
public class AttachmentTests(PostgresFixture fixture) : DatabaseTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));

    private sealed class Factory(string cs, TimeProvider time) : ApiFactory(cs)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.AddTestAuthentication();
                services.AddSingleton(time);
            });
        }
    }

    private Factory? _api;
    private Factory Api => _api ??= CreateApi(cs => new Factory(cs, _time));
    private HttpClient As(User user) => Api.CreateClient().As(user.Id);

    private static async Task<JsonElement> Json(HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private User _admin = null!, _member = null!, _outsider = null!;
    private Board _board = null!, _other = null!;
    private Guid _ticket;

    private async Task SetUpAsync()
    {
        _admin = await TestUsers.AddAsync(NewContext(), "boardadmin@example.test");
        _member = await TestUsers.AddAsync(NewContext(), "member@example.test");
        _outsider = await TestUsers.AddAsync(NewContext(), "outsider@example.test");
        _board = await AddBoardAsync("SOC");
        _other = await AddBoardAsync("HR", withOutsider: true);
        _ticket = await AddTicket("Launch");
    }

    private async Task<Board> AddBoardAsync(string prefix, bool withOutsider = false)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = prefix, Prefix = prefix, CreatedAt = _time.GetUtcNow() };
        foreach (var (name, category, position) in Column.Defaults)
            board.Columns.Add(new Column { Id = Guid.NewGuid(), Name = name, Category = category, Position = position });
        board.Members.Add(new BoardMember { UserId = _admin.Id, Role = BoardRole.Admin, AddedAt = _time.GetUtcNow() });
        board.Members.Add(new BoardMember { UserId = (withOutsider ? _outsider : _member).Id, Role = BoardRole.Member, AddedAt = _time.GetUtcNow() });
        var db = NewContext();
        db.Boards.Add(board);
        await db.SaveChangesAsync();
        return board;
    }

    private async Task<Guid> AddTicket(string title, Board? board = null)
    {
        var b = board ?? _board;
        var column = await NewContext().Columns.Where(c => c.BoardId == b.Id && c.Name == "To Do").Select(c => c.Id).SingleAsync();
        var r = await As(_admin).PostAsJsonAsync($"/api/boards/{b.Id}/tickets", new { columnId = column, title });
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    private Task<HttpResponseMessage> Upload(byte[] bytes, string name, string type, bool inline = false, Guid? ticket = null,
        User? by = null, Board? board = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(file, "file", name);
        if (inline)
            form.Add(new StringContent("true"), "inline");
        return As(by ?? _member).PostAsync($"/api/boards/{(board ?? _board).Id}/tickets/{ticket ?? _ticket}/attachments", form);
    }

    private async Task<Guid> UploadId(byte[] bytes, string name, string type, bool inline = false, Guid? ticket = null) =>
        (await Json(await Upload(bytes, name, type, inline, ticket))).GetProperty("id").GetGuid();

    private string FileOf(Guid id) => Path.Combine(Api.AttachmentsPath, id.ToString("N"));

    private Task<HttpResponseMessage> Download(Guid id, User? by = null, Board? board = null) =>
        As(by ?? _member).GetAsync($"/api/boards/{(board ?? _board).Id}/attachments/{id}");

    [Fact]
    public async Task Upload_list_and_download_a_file_stored_under_its_id()
    {
        await SetUpAsync();

        var r = await Upload("hello"u8.ToArray(), "../../etc/brief.txt", "text/plain");

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var created = await Json(r);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("brief.txt", created.GetProperty("fileName").GetString()); // the name only, never a path
        Assert.Equal($"/api/boards/{_board.Id}/attachments/{id}", created.GetProperty("url").GetString());
        Assert.Equal(["hello"], [File.ReadAllText(FileOf(id))]);
        Assert.Single(Directory.GetFiles(Api.AttachmentsPath));

        var list = await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/attachments"));
        Assert.Equal(id, Assert.Single(list.EnumerateArray()).GetProperty("id").GetGuid());

        var download = await Download(id);
        Assert.Equal("hello", await download.Content.ReadAsStringAsync());
        var activity = NewContext().TicketActivity.Single(a => a.TicketId == _ticket && a.Type == TicketActivityType.AttachmentAdded);
        Assert.Equal("brief.txt", activity.NewValue);
    }

    [Theory]
    [InlineData("chart.png", "image/png", true)]
    [InlineData("photo.jpg", "image/jpeg", true)]
    [InlineData("page.html", "text/html", false)]
    [InlineData("logo.svg", "image/svg+xml", false)]
    [InlineData("report.pdf", "application/pdf", false)]
    public async Task Only_raster_images_are_shown_everything_else_is_a_download(string name, string type, bool shown)
    {
        await SetUpAsync();
        var id = await UploadId(type == "image/jpeg" ? Jpeg : Png, name, type);

        var r = await Download(id);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(shown ? type : "application/octet-stream", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal(shown ? "inline" : "attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(name, r.Content.Headers.ContentDisposition.FileNameStar);
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.StartsWith("sandbox", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-cache", r.Headers.CacheControl!.NoCache ? "no-cache" : null);

        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/boards/{_board.Id}/attachments/{id}");
        request.Headers.IfNoneMatch.Add(r.Headers.ETag!);
        var again = await As(_member).SendAsync(request);
        Assert.Equal(HttpStatusCode.NotModified, again.StatusCode); // after the access check, without the body
        var outsider = new HttpRequestMessage(HttpMethod.Get, $"/api/boards/{_board.Id}/attachments/{id}");
        outsider.Headers.IfNoneMatch.Add(r.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotFound, (await As(_outsider).SendAsync(outsider)).StatusCode);
    }

    [Fact]
    public async Task Files_over_25_MB_are_refused_and_leave_nothing()
    {
        await SetUpAsync();

        var justOver = await Upload(new byte[Attachment.MaxBytes + 1], "big.bin", "application/octet-stream");
        var wayOver = await Upload(new byte[Attachment.MaxBytes + 1024 * 1024], "bigger.bin", "application/octet-stream");
        var exactly = await Upload(new byte[Attachment.MaxBytes], "max.bin", "application/octet-stream");

        Assert.Equal(HttpStatusCode.BadRequest, justOver.StatusCode);
        Assert.Equal("FILE_TOO_LARGE", await Code(justOver));
        // Kestrel answers 413 first; the test host has no body limit, so the service answers 400. Same code.
        Assert.Contains(wayOver.StatusCode, new[] { HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.BadRequest });
        Assert.Equal("FILE_TOO_LARGE", await Code(wayOver));
        Assert.Equal(HttpStatusCode.Created, exactly.StatusCode);
        Assert.Single(Directory.GetFiles(Api.AttachmentsPath));
        Assert.Single(NewContext().Attachments);
    }

    [Fact]
    public async Task Another_boards_attachment_is_not_found()
    {
        await SetUpAsync();
        var id = await UploadId(Png, "chart.png", "image/png");

        // Someone on another board, asking through their own board.
        var viaOwnBoard = await Download(id, by: _outsider, board: _other);
        var viaItsBoard = await Download(id, by: _outsider);
        var delete = await As(_outsider).DeleteAsync($"/api/boards/{_other.Id}/attachments/{id}");
        var upload = await Upload(Png, "x.png", "image/png", by: _outsider, board: _other); // a ticket of another board

        Assert.Equal(HttpStatusCode.NotFound, viaOwnBoard.StatusCode);
        Assert.Equal("ATTACHMENT_NOT_FOUND", await Code(viaOwnBoard));
        Assert.Equal(HttpStatusCode.NotFound, viaItsBoard.StatusCode);
        Assert.Equal("BOARD_NOT_FOUND", await Code(viaItsBoard));
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, upload.StatusCode);
        Assert.Equal("TICKET_NOT_FOUND", await Code(upload));
        Assert.True(File.Exists(FileOf(id)));
    }

    [Fact]
    public async Task An_upload_without_a_file_is_refused()
    {
        await SetUpAsync();
        var form = new MultipartFormDataContent { { new StringContent("true"), "inline" } };

        var r = await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/attachments", form);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.True((await Json(r)).GetProperty("errors").TryGetProperty("file", out _));
    }

    [Fact]
    public async Task Deleting_an_attachment_hides_it_and_logs_it_and_for_good_removes_its_file()
    {
        await SetUpAsync();
        var id = await UploadId(Png, "chart.png", "image/png");

        var r = await As(_member).DeleteAsync($"/api/boards/{_board.Id}/attachments/{id}");
        var again = await As(_member).DeleteAsync($"/api/boards/{_board.Id}/attachments/{id}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Empty(NewContext().Attachments);
        Assert.Equal("chart.png", NewContext().TicketActivity.Single(a => a.Type == TicketActivityType.AttachmentRemoved).OldValue);
        Assert.Equal(HttpStatusCode.NotFound, (await Download(id)).StatusCode);
        Assert.True(File.Exists(FileOf(id))); // it can be restored (#231)

        await DeleteForGoodAsync(As(_admin), id);
        Assert.False(File.Exists(FileOf(id)));
        Assert.Empty(NewContext().Attachments.WithDeleted());
    }

    [Fact]
    public async Task A_file_that_cant_be_removed_doesnt_fail_the_delete()
    {
        await SetUpAsync();
        var id = await UploadId(Png, "chart.png", "image/png");
        // Something the storage can't delete as a file (like a locked file or a read-only volume).
        File.Delete(FileOf(id));
        Directory.CreateDirectory(FileOf(id));

        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/attachments/{id}");
        await DeleteForGoodAsync(As(_admin), id);

        Assert.Empty(NewContext().Attachments.WithDeleted());
        Directory.Delete(FileOf(id));
    }

    [Fact]
    public async Task Deleting_a_ticket_removes_its_files_and_inline_images()
    {
        await SetUpAsync();
        var file = await UploadId(Png, "chart.png", "image/png");
        var image = await UploadId(Png, "pasted.png", "image/png", inline: true);
        var keep = await UploadId(Png, "other.png", "image/png", ticket: await AddTicket("Other"));

        var r = await As(_admin).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}");

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.True(File.Exists(FileOf(file)) && File.Exists(FileOf(image))); // the ticket can be restored (#231)

        await DeleteForGoodAsync(As(_admin), _ticket);
        Assert.False(File.Exists(FileOf(file)));
        Assert.False(File.Exists(FileOf(image)));
        Assert.True(File.Exists(FileOf(keep)));
        Assert.Equal([keep], NewContext().Attachments.WithDeleted().Select(a => a.Id).ToList());
    }

    [Fact]
    public async Task Archived_tickets_keep_their_files_read_only()
    {
        await SetUpAsync();
        var id = await UploadId(Png, "chart.png", "image/png");
        await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/archive", null);

        var upload = await Upload(Png, "more.png", "image/png");
        var delete = await As(_member).DeleteAsync($"/api/boards/{_board.Id}/attachments/{id}");

        Assert.Equal(HttpStatusCode.Conflict, upload.StatusCode);
        Assert.Equal("TICKET_ARCHIVED", await Code(upload));
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Download(id)).StatusCode);
        Assert.True(File.Exists(FileOf(id)));
    }

    [Fact]
    public async Task An_image_type_is_only_believed_when_the_bytes_agree()
    {
        await SetUpAsync();
        var page = "<html><script>alert(1)</script>"u8.ToArray();

        var inline = await Upload(page, "x.png", "image/png", inline: true);
        var file = await UploadId(page, "x.png", "image/png");
        var mislabelled = await UploadId(Png, "x.jpg", "image/jpeg");

        Assert.Equal("ATTACHMENT_NOT_IMAGE", await Code(inline));
        var download = await Download(file);
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("image/png", (await Download(mislabelled)).Content.Headers.ContentType!.MediaType);
        // The refused inline upload left no file behind.
        Assert.Equal(new[] { file, mislabelled }.Order(),
            Api.Services.GetRequiredService<MarketingKanban.Application.Abstractions.IAttachmentStorage>().List().Select(f => f.Id).Order());
    }

    [Fact]
    public async Task Inline_images_must_be_images_and_stay_out_of_the_list()
    {
        await SetUpAsync();

        var html = await Upload("<script>"u8.ToArray(), "x.html", "text/html", inline: true);
        var svg = await Upload("<svg/>"u8.ToArray(), "x.svg", "image/svg+xml", inline: true);
        var png = await Upload(Png, "pasted.png", "image/png", inline: true);

        Assert.Equal("ATTACHMENT_NOT_IMAGE", await Code(html));
        Assert.Equal("ATTACHMENT_NOT_IMAGE", await Code(svg));
        Assert.Equal(HttpStatusCode.Created, png.StatusCode);
        Assert.Empty((await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/attachments"))).EnumerateArray());
        Assert.Empty(NewContext().TicketActivity.Where(a => a.Type == TicketActivityType.AttachmentAdded));
    }

    [Fact]
    public async Task An_inline_image_survives_the_sanitizer_in_the_description()
    {
        await SetUpAsync();
        var image = await UploadId(Png, "pasted.png", "image/png", inline: true);
        var url = Attachment.UrlOf(_board.Id, image);
        var version = (await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{_ticket}"))).GetProperty("version").GetUInt32();

        var r = await As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{_ticket}",
            new { title = "Launch", description = $"<p>See</p><img src=\"{url}\">", dueDate = (string?)null, priority = (string?)null, version });

        Assert.Contains($"<img src=\"{url}\">", (await Json(r)).GetProperty("description").GetString());
    }

    private async Task<SweepResult> Sweep()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AttachmentSweeper>().SweepAsync(CancellationToken.None);
    }

    private async Task Describe(Guid ticket, string description)
    {
        var version = (await Json(await As(_member).GetAsync($"/api/boards/{_board.Id}/tickets/{ticket}"))).GetProperty("version").GetUInt32();
        var r = await As(_member).PutAsJsonAsync($"/api/boards/{_board.Id}/tickets/{ticket}",
            new { title = "t", description, dueDate = (string?)null, priority = (string?)null, version });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task The_sweep_removes_inline_images_no_description_uses_after_a_day()
    {
        await SetUpAsync();
        var used = await UploadId(Png, "used.png", "image/png", inline: true);
        var copied = await UploadId(Png, "copied.png", "image/png", inline: true);
        var dropped = await UploadId(Png, "dropped.png", "image/png", inline: true);
        var file = await UploadId(Png, "file.png", "image/png"); // a listed file is never swept
        await Describe(_ticket, $"<img src=\"{Attachment.UrlOf(_board.Id, used)}\">");
        await Describe(await AddTicket("Copy"), $"<img src=\"{Attachment.UrlOf(_board.Id, copied)}\">"); // pasted into another ticket

        _time.Advance(TimeSpan.FromHours(23));
        var young = await UploadId(Png, "young.png", "image/png", inline: true); // pasted, autosave not there yet
        _time.Advance(TimeSpan.FromHours(2));
        var result = await Sweep();

        Assert.Equal(1, result.UnusedInlineImages);
        Assert.False(File.Exists(FileOf(dropped)));
        Assert.Equal(new[] { used, copied, file, young }.Order(), NewContext().Attachments.Select(a => a.Id).ToList().Order());
        Assert.All(new[] { used, copied, file, young }, id => Assert.True(File.Exists(FileOf(id))));
    }

    [Fact]
    public async Task The_sweep_removes_files_without_a_row_after_an_hour()
    {
        await SetUpAsync();
        var known = await UploadId(Png, "chart.png", "image/png");
        var oldOrphan = Guid.NewGuid();
        var newOrphan = Guid.NewGuid();
        var oldPartial = Guid.NewGuid();
        File.WriteAllBytes(FileOf(oldOrphan), Png);
        File.WriteAllBytes(FileOf(newOrphan), Png);
        File.WriteAllBytes(FileOf(oldPartial) + ".partial", Png);
        File.WriteAllText(Path.Combine(Api.AttachmentsPath, "not-an-attachment.txt"), "x");
        var twoHoursAgo = _time.GetUtcNow().UtcDateTime.AddHours(-2);
        foreach (var path in new[] { FileOf(known), FileOf(oldOrphan), FileOf(oldPartial) + ".partial" })
            File.SetLastWriteTimeUtc(path, twoHoursAgo);
        File.SetLastWriteTimeUtc(FileOf(newOrphan), _time.GetUtcNow().UtcDateTime.AddMinutes(-10));

        var result = await Sweep();

        Assert.Equal(2, result.OrphanFiles);
        Assert.False(File.Exists(FileOf(oldOrphan)));
        Assert.False(File.Exists(FileOf(oldPartial) + ".partial"));
        Assert.True(File.Exists(FileOf(newOrphan)));
        Assert.True(File.Exists(FileOf(known)));
        Assert.True(File.Exists(Path.Combine(Api.AttachmentsPath, "not-an-attachment.txt")));
    }

    private async Task SetDescriptionAsync(Guid ticket, params Guid[] images)
    {
        var html = string.Concat(images.Select(i => $"<p>x</p><img src=\"{Attachment.UrlOf(_board.Id, i)}\">"));
        await NewContext().Tickets.Where(t => t.Id == ticket).ExecuteUpdateAsync(s => s.SetProperty(t => t.Description, html));
    }

    private async Task<SweepResult> SweepAsync()
    {
        using var scope = Api.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AttachmentSweeper>().SweepAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Deleting_a_ticket_keeps_the_images_a_copy_of_its_description_shows_until_nothing_does()
    {
        await SetUpAsync();
        var copied = await UploadId(Png, "copied.png", "image/png", inline: true);
        var own = await UploadId(Png, "own.png", "image/png", inline: true);
        var file = await UploadId("x"u8.ToArray(), "brief.txt", "text/plain");
        var copy = await AddTicket("Copy");
        await SetDescriptionAsync(_ticket, copied, own);
        await SetDescriptionAsync(copy, copied);

        Assert.Equal(HttpStatusCode.NoContent, (await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}")).StatusCode);

        foreach (var forGood in new[] { false, true })
        {
            if (forGood) await DeleteForGoodAsync(As(_admin), _ticket);
            Assert.Equal(HttpStatusCode.OK, (await Download(copied)).StatusCode);
            foreach (var gone in new[] { own, file })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await Download(gone)).StatusCode);
                Assert.Equal(!forGood, File.Exists(FileOf(gone)));
            }
        }
        // Still only for people on the board.
        Assert.Equal(HttpStatusCode.NotFound, (await Download(copied, _outsider)).StatusCode);

        _time.Advance(AttachmentSweeper.InlineGrace + TimeSpan.FromMinutes(1));
        Assert.Equal(0, (await SweepAsync()).UnusedInlineImages);
        Assert.Equal(HttpStatusCode.OK, (await Download(copied)).StatusCode);

        await SetDescriptionAsync(copy);
        Assert.Equal(1, (await SweepAsync()).UnusedInlineImages);
        Assert.Equal(HttpStatusCode.NotFound, (await Download(copied)).StatusCode);
        Assert.False(File.Exists(FileOf(copied)));
    }

    [Fact]
    public async Task A_duplicate_keeps_its_images_when_the_original_is_deleted_for_good()
    {
        await SetUpAsync();
        var image = await UploadId(Png, "plan.png", "image/png", inline: true);
        await SetDescriptionAsync(_ticket, image);
        Assert.Equal(HttpStatusCode.Created, (await As(_member).PostAsync($"/api/boards/{_board.Id}/tickets/{_ticket}/duplicate", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}")).StatusCode);
        await DeleteForGoodAsync(As(_admin), _ticket);
        _time.Advance(AttachmentSweeper.InlineGrace + TimeSpan.FromMinutes(1));

        Assert.Equal(0, (await SweepAsync()).UnusedInlineImages);
        Assert.Contains(image.ToString(), (await NewContext().Tickets.SingleAsync()).Description);
        Assert.Equal(HttpStatusCode.OK, (await Download(image)).StatusCode);
    }

    [Fact]
    public async Task Deleting_a_ticket_keeps_the_images_a_recurring_ticket_shows()
    {
        await SetUpAsync();
        var image = await UploadId(Png, "weekly.png", "image/png", inline: true);
        await using (var db = NewContext())
        {
            db.RecurringTasks.Add(new RecurringTask
            {
                Id = Guid.NewGuid(), BoardId = _board.Id, ColumnId = _board.Columns.First().Id, Title = "Weekly", CreatedById = _admin.Id,
                Description = $"<img src=\"{Attachment.UrlOf(_board.Id, image)}\">", StartDate = new DateOnly(2026, 12, 14), NextRunDate = new DateOnly(2026, 12, 14), Weekdays = Weekdays.Monday,
            });
            await db.SaveChangesAsync();
        }
        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}");
        Assert.Equal(HttpStatusCode.OK, (await Download(image)).StatusCode);
    }

    [Fact]
    public async Task Another_boards_description_does_not_keep_an_image()
    {
        await SetUpAsync();
        var image = await UploadId(Png, "a.png", "image/png", inline: true);
        var foreign = await AddTicket("Elsewhere", _other);
        await SetDescriptionAsync(foreign, image);
        await As(_member).DeleteAsync($"/api/boards/{_board.Id}/tickets/{_ticket}");
        Assert.Equal(HttpStatusCode.NotFound, (await Download(image)).StatusCode);
    }

    [Theory]
    [InlineData("report.pdf", "report.pdf")]
    [InlineData("C:\\Users\\ann\\report.pdf", "report.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("a\u0000b\r\n.txt", "ab.txt")]
    [InlineData("   ", "file")]
    [InlineData(null, "file")]
    public void File_names_are_only_names(string? input, string expected)
    {
        Assert.Equal(expected, AttachmentService.CleanName(input));
    }

    [Fact]
    public void Long_file_names_keep_their_extension()
    {
        var name = AttachmentService.CleanName(new string('a', 300) + ".pdf");

        Assert.Equal(Attachment.MaxFileNameLength, name.Length);
        Assert.EndsWith(".pdf", name);
    }
}
