using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Playtrough.Api.Hubs;
using Playtrough.Api.Recommendations;

namespace Playtrough.Api.Controllers;

[ApiController, Authorize, Route("api/recommendations/me"), Tags("Recommendations")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
public sealed class RecommendationsController(RecommendationRequests recommendations) : ControllerBase
{
    /// <summary>Consultar las recomendaciones recientes de la cuenta autenticada.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(RecommendationStateView), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecommendationStateView>> Current(CancellationToken ct)
        => UserId() is { } user ? Ok(await recommendations.CurrentAsync(user, ct)) : Challenge();

    /// <summary>Consultar el cupo y el próximo reinicio a medianoche de Buenos Aires.</summary>
    [HttpGet("quota")]
    [ProducesResponseType(typeof(RecommendationQuotaView), StatusCodes.Status200OK)]
    public async Task<ActionResult<RecommendationQuotaView>> Quota(CancellationToken ct)
        => UserId() is { } user ? Ok(await recommendations.QuotaAsync(user, ct)) : Challenge();

    /// <summary>Guardar o retirar la valoración de un juego recomendado a la cuenta autenticada.</summary>
    /// <remarks>Enviá isHelpful como true, false o null para retirar el voto.</remarks>
    [HttpPut("generations/{generationId:long}/items/{gameId:int}/feedback")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Feedback(long generationId, int gameId, RecommendationFeedbackRequest request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Challenge();
        return await recommendations.SetFeedbackAsync(user, generationId, gameId, request, ct)
            ? NoContent()
            : Failure(404, "recommendation_item_not_found", "No encontramos ese juego en tus recomendaciones.");
    }

    /// <summary>Recuperar recomendaciones compatibles o solicitar una generación para la cuenta.</summary>
    /// <remarks>Usá el mismo operationId para reintentar. Enviá refresh con true y un nuevo operationId para regenerar.</remarks>
    [HttpPost("generations")]
    [ProducesResponseType(typeof(RecommendationRequestView), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<RecommendationRequestView>> Generate(GenerateRecommendationsRequest request, CancellationToken ct)
    {
        if (UserId() is not { } user) return Challenge();
        if (request.OperationId == Guid.Empty)
        {
            ModelState.AddModelError("operationId", "Indicá un identificador de operación válido.");
            return ValidationProblem(ModelState);
        }
        try { return Ok(await recommendations.GenerateAsync(user, request, ct)); }
        catch (RecommendationQuotaException error)
        {
            var (status, code, title) = error.Failure switch
            {
                RecommendationQuotaFailure.AlreadyRunning => (409, "generation_in_progress", "Ya hay una generación en curso."),
                RecommendationQuotaFailure.ReservationExpired => (409, "reservation_expired", "La reserva venció. Volvé a intentar."),
                RecommendationQuotaFailure.LimitReached => (429, "quota_exhausted", "Alcanzaste tu cuota diaria."),
                RecommendationQuotaFailure.AttemptsReached => (429, "attempts_exhausted", "Alcanzaste el límite diario de intentos fallidos."),
                _ => (503, "recommendations_unavailable", "Las recomendaciones no están disponibles para esta cuenta."),
            };
            return Failure(status, code, title);
        }
        catch (RecommendationGenerationException error)
        {
            return error.Failure switch
            {
                RecommendationGenerationFailure.ContextChanged => Failure(409, "context_changed", "Tu contexto cambió. Volvé a intentar."),
                RecommendationGenerationFailure.NoCandidates => Failure(422, "no_candidates", "Todavía no hay juegos para recomendar."),
                RecommendationGenerationFailure.NoNewCandidates => Failure(422, "no_new_candidates", "No hay otros juegos aptos para recomendar."),
                _ => Failure(422, "no_suggestions", "No encontramos sugerencias para el contexto actual."),
            };
        }
        catch (RecommendationProviderException error)
        {
            return error.Failure switch
            {
                RecommendationFailure.Timeout => Failure(504, "provider_timeout", "La generación tardó demasiado."),
                RecommendationFailure.InvalidResponse or RecommendationFailure.Rejected
                    => Failure(502, "invalid_provider_result", "No pudimos obtener recomendaciones válidas."),
                RecommendationFailure.RateLimited => Failure(503, "provider_busy", "El proveedor está ocupado. Probá más tarde."),
                _ => Failure(503, "recommendations_unavailable", "Las recomendaciones no están disponibles en este momento."),
            };
        }
    }

    private int? UserId() => JwtHubUserIdProvider.GetUserId(User) is { } subject
        ? int.Parse(subject, CultureInfo.InvariantCulture) : null;

    private ObjectResult Failure(int status, string code, string title)
        => Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
