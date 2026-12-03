namespace Playtrough.Api.Models;

public sealed class RecommendationGeneration
{
    public long Id { get; init; }
    public int UserId { get; init; }
    public Guid OperationId { get; init; }
    public int ContextVersion { get; init; }
    public required string ContextHash { get; init; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public required string PromptVersion { get; init; }
    public bool LimitedContext { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public ICollection<RecommendationItem> Items { get; } = new List<RecommendationItem>();
}

public sealed class RecommendationItem
{
    public long GenerationId { get; init; }
    public int GameId { get; init; }
    public int Position { get; init; }
    public required string Reason { get; init; }
    public bool? IsHelpful { get; init; }
}
