namespace MarketingKanban.Domain.Entities;

/// <summary>
/// Someone who gets the ticket's notifications (business-rules#Notifications). The creator and every
/// assignee become watchers automatically; anyone on the board adds or removes watchers. Removed with
/// the ticket, and when its user leaves the board.
/// </summary>
public class TicketWatcher
{
    public Guid TicketId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset AddedAt { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User User { get; set; } = null!;
}
