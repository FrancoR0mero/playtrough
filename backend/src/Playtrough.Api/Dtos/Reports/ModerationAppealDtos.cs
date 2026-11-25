using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Reports;

public sealed record AccountModerationItem(string DecisionId, string ContentType, string Source, DateTime CreatedAt,
    string Reason, bool CanAppeal, bool Restored, ModerationAppealSummary? Appeal);

public sealed record ModerationAppealSummary(string Status, string Reason, DateTime CreatedAt, DateTime? ResolvedAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitModerationAppeal([Required, MaxLength(1000)] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviewModerationAppeal(Guid ConcurrencyToken, bool? Accept, [Required, MaxLength(1000)] string Reason);
