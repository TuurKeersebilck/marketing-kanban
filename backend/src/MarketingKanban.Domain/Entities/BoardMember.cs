using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A user's membership of one board. Workspace Admins need no row: they have every permission on
/// every board.
/// </summary>
public class BoardMember
{
    public Guid BoardId { get; set; }
    public Guid UserId { get; set; }
    public BoardRole Role { get; set; } = BoardRole.Member;
    public DateTimeOffset AddedAt { get; set; }

    public Board Board { get; set; } = null!;
    public User User { get; set; } = null!;
}
