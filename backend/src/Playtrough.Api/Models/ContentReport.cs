namespace Playtrough.Api.Models;

public enum ReportContentType { Review, Comment, Message, Profile }
public enum ReportReason { Harassment, Hate, Spam, Other }

public sealed class ContentReport
{
    public long Id { get; set; }
    public int ReporterId { get; init; }
    public int ContentOwnerId { get; init; }
    public ReportContentType ContentType { get; init; }
    public long ContentId { get; init; }
    public required string ContentVersion { get; init; }
    public ReportReason Reason { get; init; }
    public required string Evidence { get; init; }
    public DateTime CreatedAt { get; init; }
    public long CaseId { get; init; }
    public ModerationCase? Case { get; set; }
}
