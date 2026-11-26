using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Playtrough.Api.OpenApi;

/// <summary>Documents shared API errors and the public documentation's tag descriptions.</summary>
public sealed class ApiDocumentationFilter : IOperationFilter, IDocumentFilter
{
    public void Apply(OpenApiDocument document, DocumentFilterContext context)
        => document.Tags = new HashSet<OpenApiTag>
        {
            new OpenApiTag { Name = "Auth", Description = "Registro, sesión, recuperación y confirmación de email." },
            new OpenApiTag { Name = "Admin", Description = "Usuarios, roles y auditoría. Requiere rol Admin." },
            new OpenApiTag { Name = "Games", Description = "Búsqueda y fichas de juegos. Requiere autenticación; límite compartido por usuario." },
            new OpenApiTag { Name = "Library", Description = "Biblioteca privada del usuario autenticado: juegos, estados, fechas y filtros." },
            new OpenApiTag { Name = "Reviews", Description = "Reseñas y puntuación de juegos locales. Requiere autenticación; escrituras limitadas por usuario." },
            new OpenApiTag { Name = "Friends", Description = "Solicitudes y amistades mutuas. Requiere autenticación; política friends-write." },
            new OpenApiTag { Name = "Groups", Description = "Creación, descubrimiento y fichas de grupos. Requiere autenticación." },
            new OpenApiTag { Name = "Notifications", Description = "Centro privado de notificaciones, contador y operaciones de lectura." },
            new OpenApiTag { Name = "Reports", Description = "Envío de reportes y cola de casos para moderadores y administradores." },
            new OpenApiTag { Name = "Subscriptions", Description = "Catálogo de planes y suscripciones." },
            new OpenApiTag { Name = "Recommendations", Description = "Recomendaciones privadas, generación y cuota por cuenta." },
            new OpenApiTag { Name = "Users", Description = "Perfiles sociales y edición del perfil propio. Requiere autenticación." },
            new OpenApiTag { Name = "Feed", Description = "Actividad visible de amigos por fecha de registro; política timeline-read compartida." },
            new OpenApiTag { Name = "Timeline", Description = "Línea de tiempo y períodos por fecha efectiva; privacidad de cuenta y política timeline-read." },
            new OpenApiTag { Name = "Reactions", Description = "Reacciones a contenido visible. Política reactions-write por usuario." },
            new OpenApiTag { Name = "Comments", Description = "Comentarios de entradas visibles. Las escrituras comparten la política comments-write." },
        };

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Responses is not { } responses) return;

        if (responses.TryGetValue("429", out var rateLimited) && rateLimited is OpenApiResponse rejection &&
            context.ApiDescription.RelativePath != "api/recommendations/me/generations")
        {
            rejection.Description = "Demasiadas solicitudes; extensions.code: rate_limited. " +
                "Retry-After indica los segundos que se deben esperar antes de reintentar.";
            rejection.Headers ??= new Dictionary<string, IOpenApiHeader>();
            rejection.Headers["Retry-After"] = new OpenApiHeader
            {
                Description = "Segundos de espera, redondeados hacia arriba (mínimo 1).",
                Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
            };
            if (rejection.Content is { } content)
                foreach (var mediaType in content.Values)
                    mediaType.Example = JsonNode.Parse("""
                        {"title":"Demasiadas solicitudes","status":429,"detail":"Se alcanzó el límite de solicitudes. Intentá nuevamente más tarde.","code":"rate_limited"}
                        """);
        }

        if (responses.TryGetValue("413", out var tooLarge) && tooLarge is OpenApiResponse bodyLimit)
            bodyLimit.Description = "El cuerpo supera el máximo configurado; extensions.code: payload_too_large.";

        if (responses.TryGetValue("401", out var unauthorized) && unauthorized is OpenApiResponse auth &&
            auth.Description is null or "Unauthorized")
            auth.Description = "Se requiere un access token válido en Authorization: Bearer.";

        if (responses.TryGetValue("403", out var forbidden) && forbidden is OpenApiResponse role &&
            role.Description is null or "Forbidden")
            role.Description = context.ApiDescription.RelativePath?.StartsWith("api/moderation/", StringComparison.Ordinal) == true
                ? "Se requiere el rol Moderator o Admin."
                : "El usuario autenticado no tiene el rol Admin requerido.";

        if (responses.TryGetValue("500", out var internalError) && internalError is OpenApiResponse error &&
            error.Description?.Contains("internal_error", StringComparison.Ordinal) != true)
            error.Description = (error.Description is null or "Internal Server Error" ? "Error interno sin detalles sensibles." : error.Description) +
                " Las excepciones no controladas usan extensions.code: internal_error.";
    }
}
