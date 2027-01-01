using System.Net;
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

    public string Convert(string markdown)
    {
        try
        {
            var document = Markdown.Parse(markdown, Pipeline);
            foreach (var heading in document.Descendants<HeadingBlock>())
                heading.Level = Math.Min(heading.Level, 3); // the sanitizer doesn't know h4 and up, and would run their text into the next
            foreach (var image in document.Descendants<LinkInline>().Where(l => l.IsImage).ToList())
            {
                image.IsImage = false;
                if (image.FirstChild is null)
                    image.AppendChild(new LiteralInline(image.Url ?? ""));
            }
            using var writer = new StringWriter();
            var renderer = new HtmlRenderer(writer);
            Pipeline.Setup(renderer);
            renderer.Render(document);
            // The editor's strikethrough. Only the renderer writes this tag: one in the text came out as &lt;del&gt;.
            return writer.ToString().Replace("<del>", "<s>").Replace("</del>", "</s>");
        }
        catch (ArgumentException) // nested deeper than Markdig accepts: nobody wrote that as markup
        {
            return $"<p>{WebUtility.HtmlEncode(markdown)}</p>";
        }
    }
}
