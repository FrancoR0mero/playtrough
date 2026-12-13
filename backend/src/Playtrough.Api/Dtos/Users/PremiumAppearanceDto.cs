using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Dtos.Users;

public sealed record PremiumAppearanceDto(bool IsPremium, string? Theme, DateTime? AccessEndsAt);

public sealed record UpdatePremiumAppearanceRequest(
    [Required, RegularExpression(@"\A(?:classic|nebula|glacial|solar)\z")] string Theme);
