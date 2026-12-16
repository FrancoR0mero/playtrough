using System.Text.Json;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Users;

public sealed record UserSummaryDto(string Username, string? AvatarUrl);
public sealed record RelationshipDto(string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RequestId = null);
public sealed record MyProfileDto(int Id, string Username, string? Email, string? AvatarUrl, string? Bio,
    DateTime CreatedAt, int FriendsCount, int PendingReceivedCount, DateTime? UsernameChangeAvailableAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HiddenByModeration = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PremiumTheme = null);
public sealed record ProfileDto(string Username, string? AvatarUrl, string? Bio, DateTime? CreatedAt,
    int? FriendsCount, RelationshipDto Relationship, bool IsRestricted, string? Restriction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HiddenByModeration = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PremiumTheme = null);
public sealed record RestrictedProfileDto(string Username, string? AvatarUrl, bool IsRestricted,
    string Restriction, RelationshipDto Relationship);

public sealed record PrivacyDto(string Visibility);
public sealed class UpdatePrivacyRequest
{
    public JsonElement Visibility { get; init; }
}

// Undefined distinguishes omitted properties from explicit null in a partial update.
public sealed class UpdateProfileRequest
{
    public JsonElement Username { get; init; }
    public JsonElement Bio { get; init; }
    public JsonElement PremiumTheme { get; init; }
}
