namespace Nodus.Domain.Entities;

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string? PasswordHash { get; set; }
    public string? GoogleId { get; set; }
    public string Nickname { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Roadmap> Roadmaps { get; set; } = new();
    /// <summary>BCrypt hash of the emailed 6-digit code; the code itself is never stored.</summary>
    public string? PasswordResetCodeHash { get; set; }
    public DateTime? PasswordResetCodeExpiresAt { get; set; }

    /// <summary>Wrong codes entered for the current reset code; back to 0 when a new code is issued.</summary>
    public int PasswordResetFailedAttempts { get; set; }

    /// <summary>Put into every JWT; incremented to invalidate all previously issued tokens.</summary>
    public int TokenVersion { get; set; }
}