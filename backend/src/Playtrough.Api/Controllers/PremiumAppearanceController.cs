using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Users;
using Playtrough.Api.Hubs;
using Playtrough.Api.Models;
using Playtrough.Api.RateLimiting;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/users/me/premium-appearance"), Tags("Users")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PremiumAppearanceController(AppDbContext db, EntitlementService entitlements) : ControllerBase
{
    private const string Classic = "classic";

    /// <summary>Consultar la apariencia Premium vigente de la cuenta autenticada.</summary>
    [HttpGet]
    public async Task<ActionResult<PremiumAppearanceDto>> Mine(CancellationToken ct)
    {
        if (UserId() is not { } id) return Challenge();
        var user = await db.Users.AsNoTracking().Where(item => item.Id == id && item.ClosedAt == null)
            .Select(item => new { item.PremiumTheme }).SingleOrDefaultAsync(ct);
        if (user is null) return NotFound();
        var access = await entitlements.ResolveAsync(id, ct);
        return Describe(access, user.PremiumTheme);
    }

    /// <summary>Guardar un tema para la cuenta autenticada mientras tenga acceso a Premium.</summary>
    [HttpPut, EnableRateLimiting(RateLimitPolicies.ProfileWrite)]
    public async Task<ActionResult<PremiumAppearanceDto>> Update(UpdatePremiumAppearanceRequest request, CancellationToken ct)
    {
        if (UserId() is not { } id) return Challenge();
        var access = await entitlements.ResolveAsync(id, ct);
        if (!CanCustomize(access))
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "La personalización requiere Premium vigente.",
                extensions: new Dictionary<string, object?> { ["code"] = "premium_required" });

        var storedTheme = request.Theme == Classic ? null : request.Theme;
        var concurrencyStamp = Guid.NewGuid().ToString("N");
        var changed = await db.Users.Where(item => item.Id == id && item.ClosedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.PremiumTheme, storedTheme)
                .SetProperty(item => item.ConcurrencyStamp, concurrencyStamp), ct);
        if (changed == 0) return NotFound();
        return Describe(access, storedTheme);
    }

    private static bool CanCustomize(EntitlementService.Access access) =>
        access.Benefits.Any(benefit => benefit.Key == PlanBenefit.PremiumAppearance && benefit.IsAvailable);

    private static PremiumAppearanceDto Describe(EntitlementService.Access access, string? theme) => CanCustomize(access)
        ? new(true, theme ?? Classic, access.AccessEndsAt)
        : new(false, null, null);

    private int? UserId() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;
}
