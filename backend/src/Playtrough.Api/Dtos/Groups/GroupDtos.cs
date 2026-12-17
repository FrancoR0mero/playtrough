using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Groups;

public record GroupDto(int Id, string Name, string Description, string Privacy,
    GroupGenreDto Genre, IReadOnlyList<GroupSubgenreDto> Subgenres, IReadOnlyList<GroupTagDto> Tags)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PhotoUrl { get; init; }
}
public sealed record GroupPageDto(IReadOnlyList<GroupDto> Items, int? NextCursor);
public sealed record GroupProfileDto(int Id, string Name, string Description, string Privacy,
    GroupGenreDto Genre, IReadOnlyList<GroupSubgenreDto> Subgenres, IReadOnlyList<GroupTagDto> Tags, string Membership)
    : GroupDto(Id, Name, Description, Privacy, Genre, Subgenres, Tags);
public sealed record GroupMembershipDto(string Status);
public sealed record GroupPeoplePageDto<T>(IReadOnlyList<T> Items, int? NextCursor);
public sealed record GroupReviewPageDto(IReadOnlyList<GroupReviewDto> Items, int? NextCursor);
public sealed record GroupReviewDto(int Id, int GameId, string GameName, string Username,
    decimal Rating, string? Text, DateTime CreatedAt, DateTime? EditedAt)
{
    public string? CoverUrl { get; init; }
    public string? AvatarUrl { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PremiumTheme { get; init; }
}
public sealed record GroupMemberDto(int UserId, string Username, string? AvatarUrl, DateTime JoinedAt, bool IsOwner);
public sealed record GroupJoinRequestDto(int Id, int UserId, string Username, string? AvatarUrl, DateTime CreatedAt);
public sealed record GroupJoinDecisionRequest(string? Decision);
public sealed record GroupGenreDto(string Id, string Name);
public sealed record GroupSubgenreDto(string Id, string Name, string GenreId, string? Alias);
public sealed record GroupTagDto(string Id, string Name, string Category);
public sealed record GroupClassificationDto(IReadOnlyList<GroupGenreDto> Genres,
    IReadOnlyList<GroupSubgenreDto> Subgenres, IReadOnlyList<GroupTagDto> Tags);

public class SaveGroupRequest
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? GenreId { get; init; }
    public string[]? SubgenreIds { get; init; }
    public string[]? TagIds { get; init; }
    public string? Privacy { get; init; }
    public bool RemovePhoto { get; init; }
}

public sealed class SaveGroupPhotoRequest : SaveGroupRequest
{
    public SaveGroupPhotoRequest() => SubgenreIds = [];

    public IFormFile? Photo { get; init; }
}
