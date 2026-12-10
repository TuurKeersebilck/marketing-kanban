using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// The database as Application services see it: query the sets with EF LINQ, then SaveChangesAsync.
/// Implemented by AppDbContext in Infrastructure; Application never references Npgsql.
/// Each feature adds its DbSets here.
/// </summary>
public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<Board> Boards { get; }
    DbSet<BoardMember> BoardMembers { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<EmailMessage> EmailMessages { get; }
    DbSet<Invite> Invites { get; }
    DbSet<PasswordResetToken> PasswordResetTokens { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
