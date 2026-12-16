using System.ComponentModel.DataAnnotations;

namespace Playtrough.Api.Dtos.Games;

public sealed record GameCoverRequest(
    [Required, MinLength(1), MaxLength(40)] int[] GameIds,
    [MaxLength(40)] int[]? BrokenGameIds);

public sealed record GameCoverDto(int GameId, string? CoverUrl, int? CheckAfterSeconds);
