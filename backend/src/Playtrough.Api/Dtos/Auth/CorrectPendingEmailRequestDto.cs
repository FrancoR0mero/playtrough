using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Dtos.Auth;

public record CorrectPendingEmailRequestDto
{
    [Required, EmailAddress]
    public string Email { get; init; } = string.Empty;

    [Required, EmailAddress]
    public string NewEmail { get; init; } = string.Empty;

    [Required]
    public string Password { get; init; } = string.Empty;
}
