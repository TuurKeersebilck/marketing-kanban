namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A profile picture (#139): a small square image, at most <c>AccountService.MaxAvatarBytes</c>. Its own table so the
/// bytes are never read along with the user (sign-in, every request's session check).
/// </summary>
public class UserAvatar
{
    public Guid UserId { get; set; }
    public byte[] Content { get; set; } = [];

    /// <summary>image/png, image/jpeg or image/webp, from the file's first bytes.</summary>
    public string ContentType { get; set; } = "";
}
