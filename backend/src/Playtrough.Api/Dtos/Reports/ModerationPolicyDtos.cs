using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Reports;

public sealed record ModerationPolicySettings(bool DeploymentEnabled, ModerationPolicySnapshot Current);

public sealed record ModerationPolicySnapshot(int Id, int? PreviousVersionId, int? CreatedById, DateTime? CreatedAt,
    bool AnalysisEnabled, bool FlaggedForReview, bool AutomaticHideEnabled, IReadOnlyList<ModerationThreshold> Thresholds);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ModerationThreshold([Required, MaxLength(64)] string Category, decimal? ReviewAt, decimal? HideAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateModerationPolicy([Range(1, int.MaxValue)] int ExpectedVersionId,
    [Required] bool? AnalysisEnabled, [Required] bool? FlaggedForReview, [Required] bool? AutomaticHideEnabled,
    [Required, MaxLength(32)] IReadOnlyList<ModerationThreshold?> Thresholds);
