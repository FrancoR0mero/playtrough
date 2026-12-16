namespace Playtrough.Api.Models;

public enum UserSanctionKind { Warning, Suspension }

public sealed class UserSanction
{
    internal const string CaseWarningReason = "Recibiste una advertencia por incumplir las normas de la comunidad.";

    public long Id { get; set; }
    public int UserId { get; init; }
    public int ActorId { get; init; }
    public UserSanctionKind Kind { get; init; }
    public required string Reason { get; init; }
    public DateTime StartsAt { get; init; }
    public DateTime? EndsAt { get; init; }
    public long? DecisionId { get; init; }
    public ModerationDecision? Decision { get; init; }
    public int? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewReason { get; set; }
}
