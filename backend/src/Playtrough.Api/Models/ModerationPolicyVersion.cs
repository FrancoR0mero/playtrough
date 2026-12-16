namespace Playtrough.Api.Models;

public enum ModerationRecommendation { Allow, Review, Hide }

public sealed class ModerationPolicyVersion
{
    public int Id { get; init; }
    public int? PreviousVersionId { get; init; }
    public int? CreatedById { get; init; }
    public DateTime? CreatedAt { get; init; }
    public bool AnalysisEnabled { get; init; } = true;
    public bool FlaggedForReview { get; init; }
    public bool AutomaticHideEnabled { get; init; }
    public required string RulesJson { get; init; }
}
