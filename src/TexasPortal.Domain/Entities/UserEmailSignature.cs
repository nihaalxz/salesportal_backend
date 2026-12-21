using System;

namespace TexasPortal.Domain.Entities;

public class UserEmailSignature
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long? UserEmailAccountId { get; set; }
    public string Name { get; set; } = null!;
    public string HtmlBody { get; set; } = string.Empty;
    public string? TextBody { get; set; }
    public bool IsDefault { get; set; }
    public bool IncludeOnNew { get; set; } = true;
    public bool IncludeOnReply { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public UserEmailAccount? EmailAccount { get; set; }
}
