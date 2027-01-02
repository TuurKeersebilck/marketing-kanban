using System.Text;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using MarketingKanban.Application.Abstractions;

namespace MarketingKanban.Infrastructure.Text;

public sealed class MarkdownToHtml : IMarkdownToHtml
{
    /// <summary>Shared: a pipeline is thread-safe, and making one is the expensive part.</summary>
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseAutoLinks()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseSoftlineBreakAsHardlineBreak() // a line break in Trello is one on the card too
        .Build();

    public string Convert(string markdown, bool forComment = false)
    {
        try
        {
            if (Parse(markdown) is not { } document)
                return AsTyped(markdown);
            foreach (var code in document.Descendants<FencedCodeBlock>())
                KeepFirstLine(code);
            foreach (var heading in document.Descendants<HeadingBlock>())
                heading.Level = Math.Min(heading.Level, 3); // the sanitizer doesn't know h4 and up, and would run their text into the next
            foreach (var link in document.Descendants<LinkInline>().ToList())
            {
                if (link.FirstChild is null)
                    link.AppendChild(new LiteralInline(link.Url ?? "")); // there would be nothing to see
                if (link.IsImage && IsInLink(link))
                    link.ReplaceBy(new ContainerInline()); // only its text: the link around it is where a click goes
                else
                    link.IsImage = false;
            }
            using var writer = new StringWriter();
            var renderer = new HtmlRenderer(writer);
            Pipeline.Setup(renderer);
            renderer.Render(document);
            // The editor's strikethrough. Only the renderer writes this tag: one in the text came out as &lt;del&gt;.
            var html = writer.ToString().Replace("<del>", "<s>").Replace("</del>", "</s>")
                .Replace("\n</code></pre>", "</code></pre>"); // the editor would show it as an empty line
            if (forComment) // the same goes for these
                for (var level = 1; level <= 3; level++)
                    html = html.Replace($"<h{level}>", "<p><strong>").Replace($"</h{level}>", "</strong></p>");
            return html;
        }
        catch (ArgumentException) // nested deeper than Markdig accepts: nobody wrote that as markup
        {
            return AsTyped(markdown);
        }
    }

    private static string AsTyped(string text) => $"<p>{IMarkdownToHtml.Plain(text)}</p>";

    /// <summary>
    /// "[Status]: approved" on a line of its own says where the link [Status] goes, and shows nothing. Without such a link, or
    /// when it isn't an address, it was meant as text, and is read again as that. Null when that keeps giving new ones, which nobody writes.
    /// </summary>
    private static MarkdownDocument? Parse(string markdown)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var document = Markdown.Parse(markdown, Pipeline);
            var used = document.Descendants<LinkInline>().Select(l => l.Reference).ToHashSet();
            var unused = document.Descendants<LinkReferenceDefinition>().Where(d => !used.Contains(d) || !IsAddress(d.Url)).Select(d => d.Span.Start).Order().ToList();
            if (unused.Count == 0)
                return document;
            var text = new StringBuilder(markdown.Length + unused.Count);
            var from = 0;
            foreach (var start in unused)
            {
                text.Append(markdown, from, start - from).Append('\\'); // "\[" is only a bracket
                from = start;
            }
            markdown = text.Append(markdown, from, markdown.Length - from).ToString();
        }
        return null;
    }

    /// <summary>What is behind the opening ``` is the name of a language, which isn't shown. More than one word, or nothing below it: it is code.</summary>
    private static void KeepFirstLine(FencedCodeBlock code)
    {
        var first = $"{code.Info} {code.Arguments}".Trim();
        if (first.Length == 0 || (string.IsNullOrEmpty(code.Arguments) && code.Lines.Count > 0))
            return;
        var lines = new StringLineGroup(code.Lines.Count + 1);
        lines.Add(new StringSlice(first, NewLine.LineFeed));
        for (var i = 0; i < code.Lines.Count; i++)
            lines.Add(code.Lines.Lines[i]);
        code.Lines = lines;
    }

    private static bool IsAddress(string? text) => Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "http" or "https" or "mailto";

    private static bool IsInLink(Inline inline)
    {
        for (var parent = inline.Parent; parent is not null; parent = parent.Parent)
            if (parent is LinkInline { IsImage: false })
                return true;
        return false;
    }
}
