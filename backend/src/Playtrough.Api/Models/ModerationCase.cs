namespace Playtrough.Api.Models;

public enum ModerationCaseStatus { Open, InReview, Resolved, Dismissed }
public enum ModerationPriority { Normal, High }
public enum ModerationCaseSource { Human, Ai }

public sealed class ModerationCase
{
    public long Id { get; set; }
    public int ContentOwnerId { get; init; }
    public ReportContentType ContentType { get; init; }
    public long ContentId { get; init; }
    public required string ContentVersion { get; init; }
    public ModerationCaseStatus Status { get; set; }
    public ModerationPriority Priority { get; set; }
    public ModerationCaseSource Source { get; init; }
    public DateTime CreatedAt { get; init; }
    public string? AnalysisEvidence { get; set; }
    public DateTime? EvidenceExpiresAt { get; set; }
    public int? AssignedModeratorId { get; set; }
    public Guid ConcurrencyToken { get; set; } = Guid.NewGuid();
    public ICollection<ContentReport> Reports { get; } = [];
}
