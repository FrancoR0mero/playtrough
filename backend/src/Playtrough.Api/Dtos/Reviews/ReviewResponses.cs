using System.Text.Json.Serialization;
using Playtrough.Api.Models;
using Playtrough.Api.Services.Contracts;

namespace Playtrough.Api.Dtos.Reviews;

public sealed record MyReviewDto(int Id, int GameId, decimal Rating, string? Text, DateTime CreatedAt, DateTime? EditedAt)
{
    public static MyReviewDto FromReview(Review review)
        => new(review.Id, review.GameId, review.Rating, review.Text, review.CreatedAt, review.EditedAt);
}

public sealed record UpsertReviewResponse(MyReviewDto Review, RatingSummary RatingSummary);
public sealed record DeleteReviewResponse(RatingSummary RatingSummary);

public sealed record ReviewAuthorDto(int UserId, string Username)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PremiumTheme { get; init; }
}
public sealed record ReviewListItemDto(int Id, decimal Rating, string? Text, DateTime CreatedAt, DateTime? EditedAt,
    ReviewAuthorDto Author, bool IsMine)
{
    public int LikeCount { get; init; }
    public int DislikeCount { get; init; }
    public string? MyReaction { get; init; }
}
public sealed record ReviewListResponse(IReadOnlyList<ReviewListItemDto> Items, RatingSummary RatingSummary,
    int Page, int PageSize, bool HasMore);
