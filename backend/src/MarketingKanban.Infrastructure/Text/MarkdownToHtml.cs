using Markdig;
using Markdig.Extensions.EmphasisExtras;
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
            var document = Markdown.Parse(markdown, Pipeline);
            foreach (var heading in document.Descendants<HeadingBlock>())
                heading.Level = Math.Min(heading.Level, 3); // the sanitizer doesn't know h4 and up, and would run their text into the next
            foreach (var image in document.Descendants<LinkInline>().Where(l => l.IsImage).ToList())
            {
                if (image.FirstChild is null)
                    image.AppendChild(new LiteralInline(image.Url ?? ""));
                if (IsInLink(image))
                    image.ReplaceBy(new ContainerInline()); // only its text: the link around it is where a click goes
                else
                    image.IsImage = false;
            }
            using var writer = new StringWriter();
            var renderer = new HtmlRenderer(writer);
            Pipeline.Setup(renderer);
            renderer.Render(document);
            // The editor's strikethrough. Only the renderer writes this tag: one in the text came out as &lt;del&gt;.
            var html = writer.ToString().Replace("<del>", "<s>").Replace("</del>", "</s>");
            if (forComment) // the same goes for these
                for (var level = 1; level <= 3; level++)
                    html = html.Replace($"<h{level}>", "<p><strong>").Replace($"</h{level}>", "</strong></p>");
            return html;
        }
        catch (ArgumentException) // nested deeper than Markdig accepts: nobody wrote that as markup
        {
            return $"<p>{IMarkdownToHtml.Plain(markdown)}</p>";
        }
    }

    private static bool IsInLink(Inline inline)
    {
        for (var parent = inline.Parent; parent is not null; parent = parent.Parent)
            if (parent is LinkInline { IsImage: false })
                return true;
        return false;
    }
}
