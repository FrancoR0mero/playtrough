using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Playtrough.Api.Dtos.Reports;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateContentReportRequest(
    [Required, MaxLength(16)] string ContentType,
    [Required, MaxLength(64)] string TargetId,
    [Required, MaxLength(16)] string Reason);

public sealed record ContentReportReceipt(string Id);
