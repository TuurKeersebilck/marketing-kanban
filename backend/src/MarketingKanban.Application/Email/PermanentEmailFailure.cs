namespace MarketingKanban.Application.Email;

/// <summary>
/// Thrown by an <see cref="IEmailSender"/> when retrying can't help (malformed address, recipient
/// rejected with a 5xx): the outbox fails the message at once instead of retrying for hours.
/// </summary>
public sealed class PermanentEmailFailure(string message, Exception? inner = null) : Exception(message, inner);
