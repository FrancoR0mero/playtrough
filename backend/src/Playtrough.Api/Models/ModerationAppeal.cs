namespace Playtrough.Api.Models;

public enum ModerationAppealStatus { Pending, Accepted, Rejected }

public sealed class ModerationAppeal
{
    public long Id { get; set; }
    public long DecisionId { get; init; }
    public ModerationDecision Decision { get; init; } = null!;
    public int OwnerId { get; init; }
    public required string Reason { get; init; }
    public ModerationAppealStatus Status { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ResolvedAt { get; set; }
    public int? ResolverId { get; set; }
    public string? ResolutionReason { get; set; }
}
