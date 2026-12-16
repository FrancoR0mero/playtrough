namespace Playtrough.Api.Models;

public sealed class RecommendationUsage
{
    public int UserId { get; init; }
    public DateTime WindowStart { get; init; }
    public int Used { get; init; }
    public int FailedAttempts { get; init; }
    public Guid? LeaseId { get; init; }
    public DateTime? LeaseExpiresAt { get; init; }
}
