namespace MarketingKanban.Domain.Entities;

/// <summary>
/// Someone a ticket is assigned to: a member of the ticket's board or a Workspace Admin (business-rules#Tickets).
/// Removed with the ticket, and when its user leaves the board.
/// </summary>
public class TicketAssignee
{
    public Guid TicketId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset AssignedAt { get; set; }

    public Ticket Ticket { get; set; } = null!;
    public User User { get; set; } = null!;
}
