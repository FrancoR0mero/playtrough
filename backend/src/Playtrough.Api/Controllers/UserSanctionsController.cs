using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Middleware;
using Playtrough.Api.Models;
using Playtrough.Api.Services;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UserSanctionsController(UserSanctions sanctions) : ControllerBase
{
    /// <summary>Consultar el estado y las sanciones de la cuenta autenticada.</summary>
    [HttpGet("/api/users/me/sanctions"), Tags("Users"), AllowWhileSuspended]
    public async Task<ActionResult<AccountSanctions>> Mine([FromQuery] ModerationPageRequest request, CancellationToken ct)
        => Actor() is { } actor ? Ok(await sanctions.MineAsync(actor, request, ct)) : Challenge();

    /// <summary>Consultar el historial administrativo de advertencias y suspensiones.</summary>
    [HttpGet("/api/admin/moderation/sanctions"), Tags("Admin"), Authorize(Policy = AppPolicies.RequireAdmin)]
    public async Task<ActionResult<ModerationPage<ManagedSanction>>> List([FromQuery] ManagedSanctionQuery request, CancellationToken ct)
        => Ok(await sanctions.ListAsync(request, ct));

    /// <summary>Aplicar una advertencia o suspender temporalmente una cuenta.</summary>
    [HttpPost("/api/admin/moderation/sanctions"), Tags("Admin"), Authorize(Policy = AppPolicies.RequireAdmin)]
    public async Task<ActionResult<ManagedSanction>> Create(CreateUserSanctionRequest request, CancellationToken ct)
    {
        if (Actor() is not { } actor) return Challenge();
        var kind = request.Kind switch
        {
            "warning" => (UserSanctionKind?)UserSanctionKind.Warning,
            "suspension" => UserSanctionKind.Suspension,
            _ => null,
        };
        if (kind is null) ModelState.AddModelError("kind", "Elegí un tipo de sanción válido.");
        if (kind.HasValue && (kind == UserSanctionKind.Suspension) != request.Hours.HasValue)
            ModelState.AddModelError("hours", "Solo la suspensión requiere una duración en horas.");
        var reason = Reason(request.Reason);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await sanctions.IssueAsync(actor, request.Username, kind!.Value, reason!, request.Hours, ct);
        if (result.Value is { } value) return StatusCode(StatusCodes.Status201Created, value);
        if (result.Error is null) return NotFound();
        var forbidden = result.Error == "sanction_target_forbidden";
        return Problem(statusCode: forbidden ? StatusCodes.Status403Forbidden : StatusCodes.Status409Conflict,
            title: forbidden ? "No podés sancionar a esta cuenta." : "La cuenta ya tiene una suspensión vigente.",
            extensions: new Dictionary<string, object?> { ["code"] = result.Error });
    }

    /// <summary>Registrar la revisión y levantar una suspensión vigente.</summary>
    [HttpPost("/api/admin/moderation/sanctions/{id:long:min(1)}/review"), Tags("Admin"), Authorize(Policy = AppPolicies.RequireAdmin)]
    public async Task<IActionResult> Review(long id, ReviewUserSanctionRequest request, CancellationToken ct)
    {
        if (Actor() is not { } actor) return Challenge();
        var reason = Reason(request.Reason);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var result = await sanctions.ReviewAsync(actor, id, reason!, ct);
        if (!result.Found) return NotFound();
        if (!result.Changed) return Problem(statusCode: StatusCodes.Status409Conflict,
            title: "La sanción ya fue revisada.", extensions: new Dictionary<string, object?> { ["code"] = "sanction_already_reviewed" });
        return NoContent();
    }

    private string? Reason(string text)
    {
        var reason = PlainText.Sanitize(text);
        if (reason is null || reason.EnumerateRunes().Count() > 500)
            ModelState.AddModelError("reason", "Ingresá un motivo de hasta 500 caracteres.");
        return reason;
    }

    private int? Actor() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;
}
