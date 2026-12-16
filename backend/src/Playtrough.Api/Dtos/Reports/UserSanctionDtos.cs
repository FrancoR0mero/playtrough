using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Reports;

public sealed record AccountSuspension(string Reason, DateTime EndsAt)
{
    public const string Code = "account_suspended";
    public const string Title = "Tu cuenta está suspendida temporalmente.";
    public Dictionary<string, object?> Details() => new() { ["code"] = Code, ["reason"] = Reason, ["endsAt"] = EndsAt };
}
public sealed record AccountSanction(string Id, string Kind, string Reason, DateTime StartsAt, DateTime? EndsAt, DateTime? ReviewedAt, string Status);
public sealed record AccountSanctions(AccountSuspension? Suspension, ModerationPage<AccountSanction> History);
public sealed record ManagedSanction(AccountSanction Sanction, int UserId, string? Username, int ActorId, int? ReviewedById, string? ReviewReason);

public sealed class ManagedSanctionQuery : ModerationPageRequest
{
    [MaxLength(64)] public string? Username { get; init; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateUserSanctionRequest(
    [Required, MaxLength(64)] string Username,
    [Required, MaxLength(16)] string Kind,
    [Required, MaxLength(1000)] string Reason,
    [Range(1, 720)] int? Hours);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviewUserSanctionRequest([Required, MaxLength(1000)] string Reason);
