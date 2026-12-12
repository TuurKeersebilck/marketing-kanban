using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;

namespace MarketingKanban.Application.Tickets;

public static class TicketDescription
{
    /// <summary>
    /// The one way to write a ticket's description: also sets what is derived from it (search text,
    /// checklist counts). <paramref name="html"/> is already sanitized.
    /// </summary>
    public static void SetDescription(this Ticket ticket, string? html, IDescriptionSanitizer sanitizer)
    {
        ticket.Description = html;
        ticket.DescriptionText = sanitizer.PlainText(html);
        (ticket.ChecklistTotal, ticket.ChecklistDone) = sanitizer.Checklist(html);
    }
}
