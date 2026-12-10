namespace MarketingKanban.Domain.Exceptions;

/// <summary>
/// Base for every expected, user-facing failure. <see cref="Code"/> is a stable SCREAMING_SNAKE_CASE
/// identifier the frontend can switch on; the message is for humans and may change.
/// The API maps each subclass to one HTTP status in ExceptionHandlingMiddleware.
/// </summary>
public abstract class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>404. Also used for resources that exist but belong to a board the caller can't see, so ids don't leak.</summary>
public sealed class NotFoundException(string code, string message) : DomainException(code, message);

/// <summary>400. A rule in business-rules was broken. <see cref="Errors"/> optionally maps field names to messages.</summary>
public sealed class ValidationException(
    string code,
    string message,
    IReadOnlyDictionary<string, string[]>? errors = null) : DomainException(code, message)
{
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;
}

/// <summary>409. The request conflicts with the current state, e.g. a stale row version or a duplicate prefix.</summary>
public sealed class ConflictException(string code, string message) : DomainException(code, message);

/// <summary>401. No usable signed-in user (not signed in, or the account is disabled).</summary>
public sealed class UnauthorizedException(string code, string message) : DomainException(code, message);

/// <summary>429. Too many attempts (login throttling).</summary>
public sealed class TooManyRequestsException(string code, string message) : DomainException(code, message);

/// <summary>403. The caller can see the resource but lacks the permission for this action.</summary>
public sealed class ForbiddenException(string code, string message) : DomainException(code, message);
