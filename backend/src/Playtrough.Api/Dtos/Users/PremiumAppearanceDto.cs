using System.ComponentModel.DataAnnotations;
using Playtrough.Api.Models;

namespace Playtrough.Api.Dtos.Users;

public sealed record PremiumAppearanceDto(bool IsPremium, string? Theme, DateTime? AccessEndsAt);

public sealed record UpdatePremiumAppearanceRequest(
    [Required, RegularExpression(PremiumThemes.Pattern)] string Theme);
