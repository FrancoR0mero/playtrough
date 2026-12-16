namespace Playtrough.Api.Models;

public enum ModerationAction { Hide, Dismiss, Warn, Restore, ConfirmHide }
public enum ModerationContentState { Visible, HiddenByModeration, Unavailable }

public sealed class ModerationDecision
{
    public long Id { get; set; }
    public long CaseId { get; init; }
    public int? ActorId { get; init; }
    public ModerationAction Action { get; init; }
    public required string Reason { get; init; }
    public required string ContentVersion { get; init; }
    public ModerationCaseStatus PreviousStatus { get; init; }
    public ModerationCaseStatus ResultingStatus { get; init; }
    public ModerationContentState PreviousVisibility { get; init; }
    public ModerationContentState ResultingVisibility { get; init; }
    public ModerationCaseSource Source { get; init; }
    public string? AutomaticCategory { get; init; }
    public string? AutomaticModel { get; init; }
    public int? AutomaticPolicyVersionId { get; init; }
    public DateTime CreatedAt { get; init; }
}
