using System.ComponentModel.DataAnnotations;
using Playtrough.Api.Models;

namespace Playtrough.Api.Dtos.Reports;

public sealed class ModerationAuditRequest : ModerationPageRequest
{
    public ModerationAction? Action { get; init; }
    public ModerationCaseSource? Source { get; init; }
    [Range(1, int.MaxValue)] public int? ActorId { get; init; }
    [Range(typeof(long), "1", "9223372036854775807")] public long? CaseId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

public sealed record ModerationAuditItem(string Id, string CaseId, bool CanOpenCase, int? ActorId, string? ActorUsername,
    string Action, string Reason, string ContentType, string ContentId, string ContentVersion, string Source,
    string PreviousStatus, string ResultingStatus, string PreviousVisibility, string ResultingVisibility, DateTime CreatedAt);
