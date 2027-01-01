using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Comments;

public static class CommentBody
{
    /// <summary>The one way to write a comment's text: also sets the words search looks in. <paramref name="html"/> is already sanitized.</summary>
    public static void SetBody(this Comment comment, string html, IDescriptionSanitizer sanitizer)
    {
        comment.Body = html;
        comment.BodyText = sanitizer.PlainText(html);
    }
}
