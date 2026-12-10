namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// The caller of the current request: the user id ("sub" claim) of the JWT carried in the HttpOnly
/// auth cookie. Services use this to scope
/// queries; never accept a user id from a request body instead.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The authenticated user's id, or null for an anonymous request.</summary>
    Guid? UserId { get; }
}
