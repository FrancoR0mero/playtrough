using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Playtrough.Api.Models;

namespace Playtrough.Api.Dtos.Reports;

public class ModerationPageRequest
{
    [Range(1, 100_000)] public int Page { get; init; } = 1;
    [Range(1, 50)] public int PageSize { get; init; } = 20;
    internal int Offset => (Page - 1) * PageSize;
}

public sealed class ModerationCaseListRequest : ModerationPageRequest
{
    public ModerationCaseStatus? Status { get; init; }
    public ModerationPriority? Priority { get; init; }
    public ReportContentType? ContentType { get; init; }
    public ModerationCaseSource? Source { get; init; }
    public bool AppealsOnly { get; init; }
}

public sealed record ModerationPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, bool HasMore);

public sealed record ModerationCaseSummary(string Id, string ContentType, string ContentId, string ContentVersion, string Status,
    string Priority, string Source, DateTime CreatedAt, int? AssignedModeratorId, Guid ConcurrencyToken, int ReportCount,
    bool HasPendingAppeal = false);

public sealed record ModerationReportSummary(string Id, int ReporterId, string Reason, DateTime CreatedAt);

public sealed record ModerationEvidence(string? Text, decimal? Rating, string? Username, string? AvatarReference,
    DateTime? CreatedAt, DateTime? EditedAt);

public sealed record ModerationCaseDetail(ModerationCaseSummary Case, int ContentOwnerId,
    ModerationPage<ModerationReportSummary> Reports, ModerationEvidence? Evidence, bool EvidenceExpired, bool CanRestore,
    ModerationCaseAnalysis? Analysis = null, bool HasAutomaticHide = false, ModerationAppealSummary? Appeal = null);

public sealed record ModerationCaseAnalysis(string Status, int PolicyVersion, string Model, string? Recommendation,
    bool? Flagged, IReadOnlyList<ModerationCaseSignal> Signals);

public sealed record ModerationCaseSignal(string Category, bool Flagged, double Score);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ClaimModerationCaseRequest(Guid ConcurrencyToken);

public sealed record ModerationCaseClaim(string Id, string Status, int AssignedModeratorId, Guid ConcurrencyToken);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ResolveModerationCaseRequest(
    Guid ConcurrencyToken,
    [Required, MaxLength(16)] string Action,
    [Required, MaxLength(1000)] string Reason);

public sealed record ModerationResolutionDto(string CaseId, string DecisionId, string Action, string Status, string Visibility,
    Guid ConcurrencyToken, DateTime CreatedAt);
