namespace Playtrough.Api.Models;

public sealed class TermsAcceptance
{
    public int UserId { get; init; }
    public required string Version { get; init; }
    public DateTime AcceptedAt { get; init; }
}
