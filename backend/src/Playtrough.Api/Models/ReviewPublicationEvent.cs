namespace Playtrough.Api.Models;

public sealed class ReviewPublicationEvent
{
    public int ReviewId { get; init; }
    public int UserId { get; init; }
    public DateTime RecordedAt { get; init; }
}
