namespace Playtrough.Api.Dtos.Auth;

public record LoginResponseDto(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresAt,
    LoginUserDto User)
{
    public string? RequiredTermsVersion { get; init; }
}

public record LoginUserDto(int Id, string Username, string Email, string Role, string? AvatarUrl = null);
