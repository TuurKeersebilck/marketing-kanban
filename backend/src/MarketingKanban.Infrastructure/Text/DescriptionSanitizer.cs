using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Ganss.Xss;
using MarketingKanban.Application.Abstractions;

namespace MarketingKanban.Infrastructure.Text;

/// <summary>
/// Starts from nothing allowed and adds what the editor produces: headings, paragraphs, bold/italic/
/// underline/strike, inline code and code blocks, quotes, lists and checklists, links and rules, and
/// images of this board's attachments; comments get a smaller set. Everything else goes, including every
/// style, class and event handler.
/// </summary>
public sealed partial class DescriptionSanitizer : IDescriptionSanitizer
{
    private static readonly string[] Tags =
    [
        "p", "br", "h1", "h2", "h3", "strong", "b", "em", "i", "u", "s", "code", "pre", "blockquote",
        "ul", "ol", "li", "a", "img", "hr",
        // Tiptap's checklist: <ul data-type="taskList"><li data-type="taskItem" data-checked><label><input type="checkbox"><span>...
        "label", "input", "span", "div",
    ];

    /// <summary>
    /// One of <see cref="Tags"/>, opening or closing, with nothing or attributes behind its name: "a&lt;b &amp;&amp; c&gt;d" isn't one.
    /// Other HTML (a table, a superscript) doesn't count: the sanitizer would drop those tags and run their text together
    /// ("10&lt;sup&gt;6&lt;/sup&gt;" as 106), so text with only such tags stays as it was written.
    /// NonBacktracking: linear, however long and odd the text is.
    /// </summary>
    private static readonly Regex KnownTag = AnyOf(Tags);

    private static Regex AnyOf(IEnumerable<string> tags) => new($@"</?(?:{string.Join('|', tags)})(?:\s+(?:[\w:-]+\s*=|checked)[^<>]*)?\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Which tags may carry each allowed attribute (an attribute not listed here isn't allowed at all).</summary>
    private static readonly Dictionary<string, HashSet<string>> AttributeTags = new()
    {
        ["href"] = ["a"],
        ["src"] = ["img"],
        ["alt"] = ["img"],
        ["type"] = ["input"],
        ["checked"] = ["input"],
        ["start"] = ["ol"],
        ["data-type"] = ["ul", "li", "span"],
        ["data-id"] = ["span"],
        ["data-checked"] = ["li"],
    };

    private static readonly HashSet<string> DropWithContent = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "template", "noscript", "iframe", "object", "embed", "svg", "math", "head", "title", "textarea", "select",
    };

    private static readonly string[] Attributes = ["href", "src", "alt", "data-type", "data-checked", "type", "checked", "start"];

    /// <summary>Inline images may only point here; #22 serves attachments at this path.</summary>
    [GeneratedRegex("^/api/boards/(?<board>[0-9a-fA-F-]{36})/attachments/[0-9a-fA-F-]{36}\\z")]
    private static partial Regex AttachmentPath();

    /// <summary>
    /// Comments (#25): text formatting, code, quotes, lists and links only. No headings, checklists or
    /// images, so a comment can't grow into a second description.
    /// </summary>
    private static readonly HashSet<string> CommentTags =
    [
        "p", "br", "strong", "b", "em", "i", "u", "s", "code", "pre", "blockquote", "ul", "ol", "li", "a",
        // Mentions (#94): <span data-type="mention" data-id="{user id}">@Name</span>, nothing else.
        "span",
    ];

    private static readonly Regex KnownCommentTag = AnyOf(CommentTags);

    private static readonly string[] CommentAttributes = ["href", "start", "data-type", "data-id"];

    /// <summary>The privacy notice and the terms (#239): the editor there has no checklists or images.</summary>
    private static readonly string[] LegalTags =
        ["p", "br", "h1", "h2", "h3", "strong", "b", "em", "i", "u", "s", "code", "pre", "blockquote", "ul", "ol", "li", "a", "hr"];

    private static readonly string[] LegalAttributes = ["href", "start"];

    public bool IsHtml(string text, bool forComment = false) => (forComment ? KnownCommentTag : KnownTag).IsMatch(text);

    public string? Sanitize(string? html, Guid boardId) => Clean(html, Tags, Attributes, boardId);

    public string? SanitizeTemplate(string? html) => Clean(html, Tags, Attributes, null);

    public string? SanitizeComment(string? html) => Clean(html, CommentTags, CommentAttributes, null, isComment: true);

    public string? SanitizeLegalText(string? html) => Clean(html, LegalTags, LegalAttributes, null);

    public IReadOnlyList<Guid> MentionIds(string html)
    {
        if (!html.Contains("mention", StringComparison.Ordinal))
            return [];
        return Mentions(new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html))
            .Select(m => Guid.Parse(m.GetAttribute("data-id")!)).Distinct().ToList();
    }

    public string ResolveMentions(string html, IReadOnlyDictionary<Guid, string> names)
    {
        if (!html.Contains("mention", StringComparison.Ordinal))
            return html;
        var document = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);
        foreach (var mention in Mentions(document).ToList())
        {
            if (names.TryGetValue(Guid.Parse(mention.GetAttribute("data-id")!), out var name))
                mention.TextContent = "@" + name;
            else
                Unwrap(mention);
        }
        return document.Body!.InnerHtml;
    }

    public string RenameMention(string html, Guid userId, string name)
    {
        var document = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);
        foreach (var mention in Mentions(document).Where(m => Guid.Parse(m.GetAttribute("data-id")!) == userId))
            mention.TextContent = "@" + name;
        return document.Body!.InnerHtml;
    }

    /// <summary>Spans the sanitizer kept as mentions: data-type="mention" and a user id, nothing inside but text.</summary>
    private static IEnumerable<IElement> Mentions(IDocument document) =>
        document.QuerySelectorAll("span[data-type='mention'][data-id]")
            .Where(s => Guid.TryParse(s.GetAttribute("data-id"), out _));

    /// <summary>The element's children take its place.</summary>
    private static void Unwrap(IElement element)
    {
        while (element.FirstChild is { } child)
            element.Parent!.InsertBefore(child, element);
        element.Remove();
    }

    public string? PlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return null;
        // A block's end is a word break; inline tags (bold inside a word) are not.
        var spaced = BlockEnd().Replace(html, " ");
        var text = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(spaced).Body?.TextContent ?? "";
        text = Whitespace().Replace(text, " ").Trim();
        return text.Length == 0 ? null : text;
    }

    public (int Total, int Done) Checklist(string? html)
    {
        if (string.IsNullOrWhiteSpace(html) || !html.Contains("taskItem", StringComparison.Ordinal))
            return (0, 0);
        var items = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html).QuerySelectorAll("li[data-type='taskItem']");
        return (items.Length, items.Count(i => i.GetAttribute("data-checked") == "true"));
    }

    public string? Untick(string? html)
    {
        if (html is null || !html.Contains("taskItem", StringComparison.Ordinal))
            return html;
        var document = new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html);
        // Without the attribute an item isn't ticked, for the editor too. "false" would make the text longer.
        foreach (var item in document.QuerySelectorAll("li[data-type='taskItem']"))
            item.RemoveAttribute("data-checked");
        foreach (var box in document.QuerySelectorAll("li[data-type='taskItem'] input"))
            box.RemoveAttribute("checked");
        return document.Body!.InnerHtml;
    }

    [GeneratedRegex(@"</(?:p|h[1-6]|li|pre|blockquote|div)>|<br\s*/?>|<hr\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <param name="boardId">Images of this board's attachments stay; null: no images at all.</param>
    private static string? Clean(string? html, IEnumerable<string> tags, IEnumerable<string> attributes, Guid? boardId, bool isComment = false)
    {
        if (string.IsNullOrWhiteSpace(html))
            return null;

        var options = HtmlSanitizerOptions.Empty();
        foreach (var tag in tags) options.AllowedTags.Add(tag);
        foreach (var attribute in attributes) options.AllowedAttributes.Add(attribute);
        // Screened against AllowedSchemes: javascript:, data:, vbscript: and the rest are dropped.
        options.UriAttributes.Add("href");
        options.UriAttributes.Add("src");
        options.AllowedSchemes.Add("http");
        options.AllowedSchemes.Add("https");
        options.AllowedSchemes.Add("mailto");

        // An unknown wrapper (pasted <font>, <table>) keeps its text; these go with everything inside.
        var sanitizer = new HtmlSanitizer(options) { KeepChildNodes = true };
        sanitizer.RemovingTag += (_, e) =>
        {
            if (DropWithContent.Contains(e.Tag.LocalName))
                e.Tag.InnerHtml = "";
        };
        // After the allowlist, on the finished tree (no removal while the sanitizer walks it).
        sanitizer.PostProcessDom += (_, e) =>
        {
            // HtmlSanitizer allows an attribute on every allowed tag: keep each only where the editor puts it.
            foreach (var element in e.Document.Body?.QuerySelectorAll("*").ToList() ?? [])
                foreach (var attribute in element.Attributes.Select(a => a.Name).ToList())
                    if (AttributeTags.TryGetValue(attribute, out var allowedOn) && !allowedOn.Contains(element.LocalName))
                        element.RemoveAttribute(attribute);
            foreach (var img in e.Document.QuerySelectorAll("img").ToList())
            {
                if (boardId is not { } board || !IsOwnAttachment(img.GetAttribute("src"), board))
                    img.Remove();
                else // one spelling, so the attachment sweep finds it with a plain match
                    img.SetAttribute("src", img.GetAttribute("src")!.ToLowerInvariant());
            }
            // Comments keep spans only as mentions: data-type="mention", a user id
            // and plain text inside. Anything else is unwrapped, its text kept.
            if (isComment)
            {
                // data-type is only for mentions here: comments have no checklists.
                foreach (var element in e.Document.QuerySelectorAll("[data-type]:not(span)").ToList())
                    element.RemoveAttribute("data-type");
                foreach (var span in e.Document.QuerySelectorAll("span").ToList())
                {
                    if (span.GetAttribute("data-type") == "mention" && Guid.TryParse(span.GetAttribute("data-id"), out var id))
                    {
                        span.SetAttribute("data-id", id.ToString());
                        span.TextContent = span.TextContent; // no markup inside a mention
                    }
                    else
                        Unwrap(span);
                }
            }
            foreach (var input in e.Document.QuerySelectorAll("input").ToList())
                if (!string.Equals(input.GetAttribute("type"), "checkbox", StringComparison.OrdinalIgnoreCase))
                    input.Remove();
            // Set here, never taken from the input (rel and target aren't on the allowlist).
            foreach (var a in e.Document.QuerySelectorAll("a"))
            {
                a.SetAttribute("rel", "noopener noreferrer");
                a.SetAttribute("target", "_blank");
            }
        };

        var clean = sanitizer.Sanitize(html).Trim();
        return HasContent(clean) ? clean : null;
    }

    private static bool IsOwnAttachment(string? src, Guid boardId)
    {
        if (src is null)
            return false;
        var match = AttachmentPath().Match(src);
        return match.Success && Guid.TryParse(match.Groups["board"].Value, out var board) && board == boardId;
    }

    /// <summary>Text, an image or a rule: "<p></p>" alone isn't a description.</summary>
    private static bool HasContent(string html) =>
        html.Contains("<img", StringComparison.Ordinal) || html.Contains("<hr", StringComparison.Ordinal)
        || !string.IsNullOrWhiteSpace(TagPattern().Replace(html, "").Replace("&nbsp;", " "));

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagPattern();
}
