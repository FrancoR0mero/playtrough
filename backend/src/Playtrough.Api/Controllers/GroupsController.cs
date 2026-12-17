using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Playtrough.Api.Data;
using Playtrough.Api.Dtos.Groups;
using Playtrough.Api.Models;
using Playtrough.Api.RateLimiting;
using Playtrough.Api.Services;
using Playtrough.Api.Services.Contracts;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/groups"), Tags("Groups")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
public sealed class GroupsController(GroupService groups, GroupClassificationService classification) : ControllerBase
{
    /// <summary>Consultar los géneros, subgéneros y etiquetas disponibles para grupos.</summary>
    [HttpGet("classification")]
    public Task<GroupClassificationDto> Classification(CancellationToken ct) => classification.GetAsync(ct);

    /// <summary>Descubrir grupos públicos y privados mediante su ficha básica.</summary>
    /// <remarks>Los filtros de texto y clasificación se combinan. Repetí subgenreIds o tagIds para exigir todas las selecciones.
    /// Usá nextCursor con los mismos filtros para continuar el listado.</remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<GroupPageDto>> List([FromQuery] string? q,
        [FromQuery] string? genreId, [FromQuery] string[]? subgenreIds, [FromQuery] string[]? tagIds,
        [FromQuery] int? cursor, [FromQuery] int limit = 20, CancellationToken ct = default)
    {
        var text = PlainText.Sanitize(q);
        if (text is { Length: > 100 }) ModelState.AddModelError("q", "La búsqueda admite hasta 100 caracteres.");
        if (!HasValidPage(cursor, limit)) return ValidationProblem(ModelState);
        var filters = await classification.ValidateAsync(genreId, subgenreIds, tagIds, ModelState, forWrite: false, ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return await groups.ListAsync(text, filters, cursor, limit, ct);
    }

    /// <summary>Consultar la ficha de un grupo y la membresía propia.</summary>
    /// <remarks>La respuesta para el propietario incluye ETag para editar o eliminar el grupo.</remarks>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<GroupProfileDto>> Get(int id, CancellationToken ct)
    {
        if (UserId() is not { } viewer) return Challenge();
        if (await groups.FindAsync(id, viewer, ct) is not { } group) return NotFound();
        if (group.Version is { } version) Response.Headers.ETag = $"\"{version:D}\"";
        return group.Profile;
    }

    /// <summary>Consultar las reseñas visibles de los miembros actuales del grupo.</summary>
    /// <remarks>Requiere membresía vigente. Aplica la privacidad de la cuenta del autor y el bloqueo bilateral.
    /// Las reseñas se ordenan por ID descendente. Usá nextCursor para seguir paginando.</remarks>
    [HttpGet("{id:int}/reviews")]
    [ProducesResponseType(typeof(GroupReviewPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<GroupReviewPageDto>> Reviews(int id, [FromQuery] int? cursor,
        [FromQuery] int limit = 20, CancellationToken ct = default)
    {
        if (UserId() is not { } viewer) return Challenge();
        if (!HasValidPage(cursor, limit)) return ValidationProblem(ModelState);
        return await groups.ListReviewsAsync(id, viewer, cursor, limit, ct) is { } page ? page : NotFound();
    }

    /// <summary>Crear un grupo y registrar al usuario autenticado como propietario y miembro.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(GroupDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<GroupDto>> Create(SaveGroupRequest request, CancellationToken ct)
        => await CreateGroup(request, null, ct);

    [HttpPost("with-photo"), Consumes("multipart/form-data"), AvatarUpload]
    [EnableRateLimiting(RateLimitPolicies.ProfileWrite)]
    public async Task<ActionResult<GroupDto>> CreateWithPhoto([FromForm] SaveGroupPhotoRequest request, CancellationToken ct)
        => await CreateGroup(request, ReadPhoto(request), ct);

    private async Task<ActionResult<GroupDto>> CreateGroup(SaveGroupRequest request, IFormFile? photo, CancellationToken ct)
    {
        if (UserId() is not { } ownerId) return Challenge();
        if (await ValidateDraft(request, null, ct) is not { } draft) return ValidationProblem(ModelState);

        var group = await groups.CreateAsync(ownerId, draft.Name, draft.Description, draft.Privacy,
            draft.Classification, ct, photo);
        return CreatedAtAction(nameof(Get), new { group.Id }, group);
    }

    /// <summary>Editar la ficha y la privacidad del grupo como propietario.</summary>
    /// <remarks>Enviá en If-Match el ETag de la ficha. Las membresías vigentes se conservan.</remarks>
    [HttpPut("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Update(int id, SaveGroupRequest request, CancellationToken ct)
        => await UpdateGroup(id, request, null, ct);

    [HttpPut("{id:int}/with-photo"), Consumes("multipart/form-data"), AvatarUpload]
    [EnableRateLimiting(RateLimitPolicies.ProfileWrite)]
    public async Task<IActionResult> UpdateWithPhoto(int id, [FromForm] SaveGroupPhotoRequest request, CancellationToken ct)
        => await UpdateGroup(id, request, ReadPhoto(request), ct);

    private async Task<IActionResult> UpdateGroup(int id, SaveGroupRequest request, IFormFile? photo, CancellationToken ct)
    {
        if (UserId() is not { } owner) return Challenge();
        var current = await groups.FindOwnedAsync(id, owner, ct);
        if (current is null) return NotFound();
        if (ReadVersion(out var version) is { } error) return error;
        if (current.ConcurrencyToken != version) return await WriteConflict(id, owner, ct);
        if (await ValidateDraft(request, current, ct) is not { } draft) return ValidationProblem(ModelState);
        if (await groups.UpdateAsync(current, version, draft.Name, draft.Description, draft.Privacy,
                draft.Classification, ct, photo, request.RemovePhoto))
            return NoContent();
        return await WriteConflict(id, owner, ct);
    }

    /// <summary>Eliminar el grupo como propietario y revocar el acceso a su ficha e interior.</summary>
    /// <remarks>Enviá en If-Match el ETag de la ficha. El grupo se retira mediante borrado lógico.</remarks>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        if (UserId() is not { } owner) return Challenge();
        if (await groups.FindOwnedAsync(id, owner, ct) is not { } current) return NotFound();
        if (ReadVersion(out var version) is { } error) return error;
        if (current.ConcurrencyToken == version && await groups.DeleteAsync(current, version, ct)) return NoContent();
        return await WriteConflict(id, owner, ct);
    }

    private IFormFile ReadPhoto(SaveGroupPhotoRequest request)
        => request.Photo is { } photo && !request.RemovePhoto && Request.Form.Files.Count == 1
            ? photo : throw new ProfileException("invalid_avatar");

    private async Task<(string Name, string Description, GroupPrivacy Privacy,
        GroupClassificationSelection Classification)?> ValidateDraft(
        SaveGroupRequest request, SocialGroup? current, CancellationToken ct)
    {
        var name = PlainText.Sanitize(request.Name);
        var description = PlainText.Sanitize(request.Description);
        var allowExistingUnclassified = request.SubgenreIds is { Length: 0 }
            && current?.GenreId == GroupClassificationCatalog.OtherGenre
            && string.Equals(request.GenreId?.Trim(), current.GenreId, StringComparison.OrdinalIgnoreCase)
            && !await groups.HasSubgenresAsync(current.Id, ct);
        var selection = await classification.ValidateAsync(request.GenreId, request.SubgenreIds, request.TagIds,
            ModelState, forWrite: true, ct, allowExistingUnclassified);
        var privacy = request.Privacy switch
        {
            "public" => GroupPrivacy.Public,
            "private" => GroupPrivacy.Private,
            _ => (GroupPrivacy?)null,
        };
        if (name is not { Length: <= SocialGroup.MaxNameLength })
            ModelState.AddModelError("name", "Ingresá un nombre de hasta 80 caracteres.");
        if (description is not { Length: <= SocialGroup.MaxDescriptionLength })
            ModelState.AddModelError("description", "Ingresá una descripción de hasta 500 caracteres.");
        if (privacy is null) ModelState.AddModelError("privacy", "Elegí público o privado.");
        return ModelState.IsValid ? (name!, description!, privacy!.Value, selection) : null;
    }

    private ObjectResult? ReadVersion(out Guid version)
    {
        version = default;
        var header = Request.Headers.IfMatch;
        if (header.Count == 0)
            return Problem(statusCode: 428, detail: "Volvé a cargar la ficha para obtener su versión.");
        var value = header.Count == 1 ? header[0]?.Trim() : null;
        if (value is { Length: 38 } && value[0] == '"' && value[^1] == '"' &&
            Guid.TryParseExact(value.AsSpan(1, 36), "D", out version)) return null;
        return Problem(statusCode: 400, detail: "If-Match debe contener el ETag de la ficha.");
    }

    private async Task<IActionResult> WriteConflict(int id, int owner, CancellationToken ct)
        => await groups.FindOwnedAsync(id, owner, ct) is null ? NotFound() :
            Problem(statusCode: 412, detail: "El grupo cambió. Volvé a cargarlo antes de continuar.",
                extensions: new Dictionary<string, object?> { ["code"] = "group_version_conflict" });

    private bool HasValidPage(int? cursor, int limit)
    {
        if (cursor is <= 0) ModelState.AddModelError("cursor", "El cursor debe ser positivo.");
        if (limit is < 1 or > 50) ModelState.AddModelError("limit", "El límite debe estar entre 1 y 50.");
        return ModelState.IsValid;
    }

    private int? UserId() => int.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
        NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
}
