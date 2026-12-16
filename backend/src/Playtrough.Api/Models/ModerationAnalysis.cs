namespace Playtrough.Api.Models;

public enum ModerationAnalysisStatus { Pending, Processing, Completed, RetryScheduled, Failed, Superseded }

public sealed class ModerationAnalysis
{
    public long Id { get; set; }
    public ReportContentType ContentType { get; init; }
    public long ContentId { get; init; }
    public Guid Revision { get; init; }
    public required string ContentVersion { get; init; }
    public required string ContentHash { get; init; }
    public int PolicyVersionId { get; init; }
    public long? CaseId { get; set; }
    public ModerationRecommendation? Recommendation { get; set; }
    public required string RequestedModel { get; init; }
    public DateTime CreatedAt { get; init; }

    public ModerationAnalysisStatus Status { get; set; }
    public int Attempts { get; set; }
    public int TotalAttempts { get; set; }
    public int RequeueCount { get; set; }
    public int? LastRequeuedById { get; set; }
    public DateTime? LastRequeuedAt { get; set; }
    public string? LastFailure { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Model { get; set; }
    public string? ResultJson { get; set; }
}
