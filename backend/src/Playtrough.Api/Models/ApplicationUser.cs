using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace Playtrough.Api.Models;

/// <summary>Application user, keyed by <see cref="int"/>.</summary>
public class ApplicationUser : IdentityUser<int>
{
    public string? AvatarFileName { get; set; }
    public bool HiddenByModeration { get; set; }
    public string? Bio { get; set; }
    [MaxLength(16)]
    public string? PremiumTheme { get; set; }
    public DateTime? UsernameChangedAt { get; set; }
    public Visibility ProfileVisibility { get; set; } = Visibility.Public;
    public Visibility HistoryVisibility { get; set; } = Visibility.Public;
    public DateTime? ClosedAt { get; set; }
    public string? ClosureContact { get; set; }

    /// <summary>UTC timestamp of user creation, set by the application on insert.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
