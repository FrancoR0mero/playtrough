using Playtrough.Api.Models;

namespace Playtrough.Api.Dtos.Reports;

public sealed class ModerationAnalysisRequest : ModerationPageRequest
{
    public ModerationAnalysisStatus? Status { get; init; }
}

public sealed record ModerationAnalysisItem(string Id, string ContentType, string ContentId, string ContentVersion,
    string Status, int Attempts, int TotalAttempts, string RequestedModel, string? Model, string? LastFailure,
    DateTime CreatedAt, DateTime NextAttemptAt, DateTime? FinishedAt, int RequeueCount, int? LastRequeuedById,
    DateTime? LastRequeuedAt, int PolicyVersion, string? Recommendation, DateTime? LeaseUntil);
