using System.Net;
using System.Text;

namespace MarketingKanban.Application.Email;

/// <summary>A rendered email: subject plus HTML and the plain-text alternative.</summary>
public sealed record EmailContent(string Subject, string Html, string Text);

/// <summary>A call-to-action button. The URL must be absolute (emails have no base URL).</summary>
public sealed record EmailAction(string Label, string Url);

/// <summary>One thing of several in an email, such as a ticket: a heading, linked when there is a URL (absolute), with lines under it.</summary>
public sealed record EmailSection(string Title, IReadOnlyList<string> Lines, string? Url = null);

/// <summary>
/// The one base layout for every email: workspace name as header, short paragraphs, optional
/// button, footer. All text is HTML-encoded here, so callers pass plain strings (user names,
/// ticket titles) and can't inject markup. Inline styles only: mail clients ignore stylesheets.
/// The header shows the workspace logo when there is one (an absolute URL to our logo endpoint).
/// </summary>
public static class EmailTemplate
{
    public static EmailContent Render(string workspaceName, string subject, IReadOnlyList<string> paragraphs,
        EmailAction? action = null, string? footer = null) =>
        Render(new EmailBranding(workspaceName, null), subject, paragraphs, action, footer);

    /// <param name="footerLinks">Small links under the footer, such as the privacy notice (#239).</param>
    /// <param name="sections">Between the paragraphs and the button.</param>
    public static EmailContent Render(EmailBranding brand, string subject, IReadOnlyList<string> paragraphs,
        EmailAction? action = null, string? footer = null, IReadOnlyList<EmailAction>? footerLinks = null,
        IReadOnlyList<EmailSection>? sections = null)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        static bool IsHttpUrl(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
        var workspaceName = brand.Name;
        if (brand.LogoUrl is not null && !IsHttpUrl(brand.LogoUrl))
            throw new ArgumentException($"The logo URL must be an absolute http(s) URL, got '{brand.LogoUrl}'.", nameof(brand));

        footerLinks ??= [];
        sections ??= [];
        foreach (var url in new[] { action?.Url }.Concat(sections.Select(s => s.Url)).Concat(footerLinks.Select(l => l.Url)))
            if (url is not null && !IsHttpUrl(url))
                throw new ArgumentException($"Email links must be absolute http(s) URLs, got '{url}'.", nameof(action));

        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
            .Append("<title>").Append(E(subject)).Append("</title></head>")
            .Append("<body style=\"margin:0;padding:24px;background:#f4f4f5;font-family:-apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif;color:#18181b;\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;margin:0 auto;background:#ffffff;border:1px solid #e4e4e7;border-radius:12px;\">")
            .Append("<tr><td style=\"padding:20px 28px;border-bottom:1px solid #e4e4e7;font-weight:600;font-size:15px;\">");
        if (brand.LogoUrl is not null)
            html.Append("<img src=\"").Append(E(brand.LogoUrl)).Append("\" alt=\"\" height=\"28\" style=\"height:28px;max-width:140px;vertical-align:middle;margin-right:10px;border:0;\">");
        html.Append(E(workspaceName)).Append("</td></tr>")
            .Append("<tr><td style=\"padding:24px 28px;font-size:15px;line-height:1.6;\">");

        foreach (var p in paragraphs)
            html.Append("<p style=\"margin:0 0 16px;\">").Append(E(p)).Append("</p>");

        foreach (var section in sections)
        {
            html.Append("<p style=\"margin:20px 0 4px;font-weight:600;word-break:break-word;\">");
            if (section.Url is null)
                html.Append(E(section.Title));
            else
                html.Append("<a href=\"").Append(E(section.Url)).Append("\" style=\"color:#4f46e5;text-decoration:none;\">").Append(E(section.Title)).Append("</a>");
            html.Append("</p>");
            foreach (var line in section.Lines)
                html.Append("<p style=\"margin:0 0 4px;font-size:14px;\">").Append(E(line)).Append("</p>");
        }

        if (action is not null)
            html.Append("<p style=\"margin:24px 0 8px;\"><a href=\"").Append(E(action.Url))
                .Append("\" style=\"display:inline-block;background:#4f46e5;color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600;\">")
                .Append(E(action.Label)).Append("</a></p>")
                .Append("<p style=\"margin:8px 0 0;font-size:12px;color:#71717a;\">Or open this link: ")
                .Append(E(action.Url)).Append("</p>");

        html.Append("</td></tr>")
            .Append("<tr><td style=\"padding:16px 28px;border-top:1px solid #e4e4e7;font-size:12px;color:#71717a;\">")
            .Append(E(footer ?? $"Sent by {workspaceName}."));
        for (var i = 0; i < footerLinks.Count; i++)
            html.Append(i == 0 ? "<br>" : " &middot; ").Append("<a href=\"").Append(E(footerLinks[i].Url))
                .Append("\" style=\"color:#71717a;\">").Append(E(footerLinks[i].Label)).Append("</a>");
        html.Append("</td></tr></table></body></html>");

        var text = new StringBuilder();
        text.Append(workspaceName).Append("\n\n");
        foreach (var p in paragraphs) text.Append(p).Append("\n\n");
        foreach (var section in sections)
        {
            text.Append(section.Title).Append('\n');
            foreach (var line in section.Lines) text.Append("- ").Append(line).Append('\n');
            if (section.Url is not null) text.Append(section.Url).Append('\n');
            text.Append('\n');
        }
        if (action is not null) text.Append(action.Label).Append(": ").Append(action.Url).Append("\n\n");
        text.Append("--\n").Append(footer ?? $"Sent by {workspaceName}.").Append('\n');
        foreach (var link in footerLinks) text.Append(link.Label).Append(": ").Append(link.Url).Append('\n');

        return new EmailContent(subject, html.ToString(), text.ToString());
    }
}
