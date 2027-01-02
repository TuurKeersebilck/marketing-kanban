using MarketingKanban.Infrastructure.Text;

namespace MarketingKanban.Tests.Tickets;

/// <summary>security#Rich text: what the editor makes survives, anything that could run script or load from elsewhere goes.</summary>
public class DescriptionSanitizerTests
{
    private static readonly Guid Board = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherBoard = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly string Attachment = $"/api/boards/{Board}/attachments/33333333-3333-3333-3333-333333333333";

    private static string? Clean(string html) => new DescriptionSanitizer().Sanitize(html, Board);

    [Theory]
    [InlineData("<p>a</p>")]
    [InlineData("one<br>two")]
    [InlineData("one<BR />two")]
    [InlineData("see <a href=\"https://example.com\">this</a>")]
    [InlineData("<ul data-type=\"taskList\"><li>a</li></ul>")]
    [InlineData("<input checked type=\"checkbox\">")]
    public void Text_with_a_tag_the_app_knows_is_html(string text) => Assert.True(new DescriptionSanitizer().IsHtml(text));

    [Theory]
    [InlineData("Press <Enter> to send")]
    [InlineData("Jan <jan@example.com>")]
    [InlineData("Ann <a.peeters@example.com> and Ilse <i@example.com>")]
    [InlineData("<https://example.com>")]
    [InlineData("a<b && c>d")]
    [InlineData("3 < 5 > 2")]
    [InlineData("List<string> or <p")]
    [InlineData("SELECT * FROM <table>")]
    [InlineData("add the missing </td>")]
    [InlineData("10<sup>6</sup> views")] // as HTML it would become 106
    [InlineData("<table><tr><td>Name</td><td>Jan</td></tr></table>")]
    [InlineData("<script>alert(1)</script>")] // shown as text, never run
    [InlineData("")]
    public void Any_other_text_is_not(string text) => Assert.False(new DescriptionSanitizer().IsHtml(text));

    [Theory]
    [InlineData("<h2>Summary</h2>", false)] // a comment has no headings: they would run into the text
    [InlineData("use the <input> element", false)]
    [InlineData("<p>a</p>", true)]
    [InlineData("<ul><li>a</li></ul>", true)]
    public void A_comment_only_counts_the_tags_it_can_show(string text, bool html) =>
        Assert.Equal(html, new DescriptionSanitizer().IsHtml(text, forComment: true));

    [Fact]
    public void Deciding_that_stays_fast_for_long_odd_text()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var piece in new[] { "<p a=", "<p ", "<", "</b x=<" })
            Assert.False(new DescriptionSanitizer().IsHtml(string.Concat(Enumerable.Repeat(piece, 100_000))));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString()); // without NonBacktracking: minutes
    }

    [Theory]
    [InlineData("<p>a</p><script>alert(1)</script>")]
    [InlineData("<p onclick=\"alert(1)\">a</p>")]
    [InlineData("<p>a<img src=x onerror=\"alert(1)\"></p>")]
    [InlineData("<p><a href=\"javascript:alert(1)\">a</a></p>")]
    [InlineData("<p><a href=\"JaVaScRiPt:alert(1)\">a</a></p>")]
    [InlineData("<p><a href=\"&#106;avascript:alert(1)\">a</a></p>")]
    [InlineData("<p><a href=\" javascript:alert(1)\">a</a></p>")]
    [InlineData("<p><a href=\"vbscript:msgbox(1)\">a</a></p>")]
    [InlineData("<p><a href=\"data:text/html,<script>alert(1)</script>\">a</a></p>")]
    [InlineData("<p>a</p><iframe src=\"https://evil.example\"></iframe>")]
    [InlineData("<p>a</p><svg><script>alert(1)</script></svg>")]
    [InlineData("<p>a</p><math><mi xlink:href=\"javascript:alert(1)\">x</mi></math>")]
    [InlineData("<p>a</p><form action=\"https://evil.example\"><button>go</button></form>")]
    [InlineData("<p style=\"background:url(javascript:alert(1))\" class=\"x\">a</p>")]
    [InlineData("<p>a</p><object data=\"x.swf\"></object><embed src=\"x.swf\">")]
    [InlineData("<p>a</p><base href=\"https://evil.example/\"><meta http-equiv=\"refresh\" content=\"0;url=https://evil.example\">")]
    [InlineData("<p>a</p><style>p{color:red}</style><link rel=\"stylesheet\" href=\"https://evil.example/x.css\">")]
    public void Strips_anything_that_runs_or_loads(string html)
    {
        var clean = Clean(html)!;

        foreach (var bad in new[] { "script", "onclick", "onerror", "javascript", "vbscript", "data:", "iframe", "svg", "math", "form",
                     "style", "class", "object", "embed", "base", "meta", "link", "evil" })
            Assert.DoesNotContain(bad, clean, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert", clean); // not even as text
        Assert.Contains(">a<", clean); // the text itself stays
    }

    [Theory]
    [InlineData("https://evil.example/pixel.png")]
    [InlineData("//evil.example/pixel.png")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("/api/boards/22222222-2222-2222-2222-222222222222/attachments/33333333-3333-3333-3333-333333333333")]
    [InlineData("/api/boards/11111111-1111-1111-1111-111111111111/attachments/33333333-3333-3333-3333-333333333333/../../../../users")]
    [InlineData("/api/boards/11111111-1111-1111-1111-111111111111/attachments/33333333-3333-3333-3333-333333333333?x=1")]
    [InlineData("/api/boards/11111111-1111-1111-1111-111111111111/attachments/33333333-3333-3333-3333-333333333333\n")]
    public void Keeps_only_images_of_this_boards_attachments(string src)
    {
        Assert.Equal("<p>a</p>", Clean($"<p>a</p><img src=\"{src}\">"));
        Assert.Contains($"<img src=\"{Attachment}\"", Clean($"<p>a</p><img src=\"{Attachment}\" alt=\"Chart\">"));
        Assert.DoesNotContain("<img", new DescriptionSanitizer().Sanitize($"<img src=\"{Attachment}\">", OtherBoard) ?? "");
    }

    [Fact]
    public void Keeps_what_the_editor_makes()
    {
        const string html =
            "<h1>Title</h1><h2>Plan</h2><h3>Step</h3>" +
            "<p><strong>bold</strong> <em>italic</em> <u>under</u> <s>gone</s> <code>x = 1</code><br>next</p>" +
            "<ul><li><p>one</p></li></ul><ol start=\"3\"><li><p>three</p></li></ol>" +
            "<ul data-type=\"taskList\"><li data-type=\"taskItem\" data-checked=\"true\"><label><input type=\"checkbox\" checked=\"checked\"><span></span></label><div><p>done</p></div></li></ul>" +
            "<blockquote><p>quote</p></blockquote><pre><code>code block</code></pre><hr>";

        Assert.Equal(html, Clean(html));
    }

    [Theory]
    [InlineData("https://example.com/a?b=1")]
    [InlineData("http://example.com")]
    [InlineData("mailto:team@example.com")]
    public void Links_keep_their_address_and_always_open_safely(string href)
    {
        var clean = Clean($"<p><a href=\"{href.Replace("&", "&amp;")}\" rel=\"opener\" target=\"_self\" onclick=\"x()\">a</a></p>");

        Assert.Equal($"<p><a href=\"{href.Replace("&", "&amp;")}\" rel=\"noopener noreferrer\" target=\"_blank\">a</a></p>", clean);
    }

    [Fact]
    public void Attributes_stay_only_on_the_tags_that_use_them()
    {
        Assert.Equal("<p>a</p><div><p>b</p></div><ul><li>c</li></ul>",
            Clean("<p href=\"https://x.example\" type=\"x\">a</p><div src=\"//x.example\" data-checked=\"true\"><p start=\"2\">b</p></div><ul><li alt=\"x\" checked>c</li></ul>"));
    }

    [Fact]
    public void Drops_inputs_other_than_checkboxes()
    {
        Assert.Equal("<p>a</p>", Clean("<p>a<input type=\"text\" value=\"x\"><input></p>"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<p></p>")]
    [InlineData("<p> </p><p>&nbsp;</p><p><br></p>")]
    [InlineData("<script>alert(1)</script>")]
    public void Nothing_left_is_no_description(string? html)
    {
        Assert.Null(new DescriptionSanitizer().Sanitize(html, Board));
    }

    [Fact]
    public void Attachment_links_are_stored_in_lower_case()
    {
        const string id = "ABCDEFAB-CDEF-ABCD-EFAB-CDEFABCDEFAB";

        Assert.Equal($"<img src=\"/api/boards/{Board}/attachments/{id.ToLowerInvariant()}\">",
            Clean($"<img src=\"/api/boards/{Board}/attachments/{id}\">"));
    }

    [Fact]
    public void An_image_alone_or_a_rule_alone_is_a_description()
    {
        Assert.NotNull(Clean($"<img src=\"{Attachment}\">"));
        Assert.NotNull(Clean("<hr>"));
    }

    private static string? CleanComment(string html) => new DescriptionSanitizer().SanitizeComment(html);

    [Fact]
    public void A_comment_keeps_text_formatting_lists_and_links()
    {
        const string html = "<p><strong>b</strong> <em>i</em> <s>s</s> <code>c</code></p><ul><li><p>x</p></li></ul>"
                            + "<ol start=\"3\"><li><p>y</p></li></ol><blockquote><p>q</p></blockquote>";

        Assert.Equal(html, CleanComment(html));
        Assert.Equal("<p><a href=\"https://example.com\" rel=\"noopener noreferrer\" target=\"_blank\">l</a></p>",
            CleanComment("<p><a href=\"https://example.com\">l</a></p>"));
    }

    [Fact]
    public void A_comment_has_no_headings_checklists_or_images_but_keeps_their_text()
    {
        var clean = CleanComment($"<h1>Title</h1><ul data-type=\"taskList\"><li data-type=\"taskItem\" data-checked=\"true\"><label><input type=\"checkbox\" checked></label><div><p>task</p></div></li></ul><p><img src=\"{Attachment}\">x</p>")!;

        foreach (var gone in new[] { "<h1", "data-type", "data-checked", "<input", "<label", "<div", "<img" })
            Assert.DoesNotContain(gone, clean);
        Assert.Contains("Title", clean);
        Assert.Contains("task", clean);
    }

    [Theory]
    [InlineData("<p>a</p><script>alert(1)</script>")]
    [InlineData("<p onclick=\"alert(1)\">a</p>")]
    [InlineData("<p><a href=\"javascript:alert(1)\">a</a></p>")]
    [InlineData("<p>a</p><iframe src=\"https://evil.example\"></iframe>")]
    public void A_comment_strips_anything_that_runs_or_loads(string html)
    {
        var clean = CleanComment(html)!;

        foreach (var bad in new[] { "script", "onclick", "javascript", "iframe", "evil", "alert" })
            Assert.DoesNotContain(bad, clean, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(">a<", clean);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<p></p>")]
    [InlineData("<p> &nbsp; </p><p><br></p>")]
    [InlineData("<script>alert(1)</script>")]
    public void An_empty_comment_is_none(string html)
    {
        Assert.Null(CleanComment(html));
    }

    [Theory]
    [InlineData(null, 0, 0)]
    [InlineData("<p>No list</p><ul><li>plain item</li></ul>", 0, 0)]
    [InlineData("<ul data-type=\"taskList\"><li data-type=\"taskItem\" data-checked=\"true\"><p>a</p></li><li data-type=\"taskItem\" data-checked=\"false\"><p>b</p></li></ul>", 2, 1)]
    // Attribute order as Tiptap writes it, and a nested checklist counts its items too.
    [InlineData("<ul data-type=\"taskList\"><li data-checked=\"true\" data-type=\"taskItem\"><p>a</p><ul data-type=\"taskList\"><li data-checked=\"true\" data-type=\"taskItem\"><p>a1</p></li></ul></li></ul>", 2, 2)]
    public void Counts_checklist_items_and_ticked_ones(string? html, int total, int done) =>
        Assert.Equal((total, done), new DescriptionSanitizer().Checklist(html));

    [Fact]
    public void Unticks_every_checklist_item_and_changes_nothing_else()
    {
        var s = new DescriptionSanitizer();
        const string plain = "<h2>Plan &amp; <strong>do</strong></h2><p>a&nbsp;b</p><hr>";
        static string Item(string ticked, string box, string inside) =>
            $"<li{ticked} data-type=\"taskItem\"><label><input type=\"checkbox\"{box}><span></span></label><div>{inside}</div></li>";
        static string List(string items) => $"<ul data-type=\"taskList\">{items}</ul>";
        const string on = " data-checked=\"true\"", box = " checked=\"checked\"";
        var html = plain + List(Item(on, box, "<p>a</p>" + List(Item(on, box, "<p>a1</p>"))) + Item(" data-checked=\"false\"", "", "<p>b</p>"));

        var unticked = s.Untick(html);

        Assert.Equal(plain + List(Item("", "", "<p>a</p>" + List(Item("", "", "<p>a1</p>"))) + Item("", "", "<p>b</p>")), unticked);
        Assert.Equal((3, 0), s.Checklist(unticked));
        Assert.Equal(unticked, s.Sanitize(unticked, Guid.NewGuid())); // what an edit later would store
        Assert.Equal(plain, s.Untick(plain));
        Assert.Null(s.Untick(null));
    }

    private static readonly Guid User = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public void Comments_keep_mentions_and_nothing_else_on_spans()
    {
        var s = new DescriptionSanitizer();
        var clean = s.SanitizeComment(
            $"<p><span data-type=\"mention\" data-id=\"{User}\" data-label=\"Bea\" class=\"m\" onclick=\"x()\"><b>@Bea</b></span>" +
            "<span data-type=\"mention\" data-id=\"not-a-guid\">@Fake</span><span style=\"color:red\">red</span></p>");

        Assert.Equal($"<p><span data-type=\"mention\" data-id=\"{User}\">@Bea</span>@Fakered</p>", clean);
        Assert.Equal([User], s.MentionIds(clean!));
    }

    [Fact]
    public void Resolving_mentions_writes_the_current_name_and_unwraps_the_rest()
    {
        var s = new DescriptionSanitizer();
        var other = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var html = $"<p><span data-type=\"mention\" data-id=\"{User}\">@Old</span> <span data-type=\"mention\" data-id=\"{other}\">@Gone</span></p>";

        Assert.Equal($"<p><span data-type=\"mention\" data-id=\"{User}\">@Bea &lt;b&gt;</span> @Gone</p>",
            s.ResolveMentions(html, new Dictionary<Guid, string> { [User] = "Bea <b>" }));
    }

    [Fact]
    public void Descriptions_dont_keep_mention_ids()
    {
        var clean = Clean($"<p><span data-type=\"mention\" data-id=\"{User}\">@Bea</span></p>")!;
        Assert.DoesNotContain("data-id", clean);
    }
}
