using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Playtrough.Api.Controllers;
using Playtrough.Api.Dtos.Users;
using Playtrough.Api.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Playtrough.Api.OpenApi;

public sealed class UsersExamplesFilter : ISchemaFilter, IOperationFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if ((context.Type == typeof(ProfileDto) || context.Type == typeof(RestrictedProfileDto)) && schema is OpenApiSchema profile)
        {
            // Disjoint oneOf alternatives: a restricted response cannot satisfy
            // the full profile schema, and cannot accidentally grow sensitive fields.
            profile.Required = new HashSet<string> { "username", "avatarUrl", "isRestricted", "restriction", "relationship" };
            if (context.Type == typeof(ProfileDto)) profile.Required.UnionWith(["bio", "createdAt", "friendsCount"]);
            else profile.AdditionalPropertiesAllowed = false;
            return;
        }
        if ((context.Type == typeof(UpdatePrivacyRequest) || context.Type == typeof(PrivacyDto)) && schema is OpenApiSchema privacy)
        {
            privacy.Type = JsonSchemaType.Object;
            privacy.Required = new HashSet<string> { "visibility" };
            privacy.Properties = new Dictionary<string, IOpenApiSchema>();
            foreach (var name in privacy.Required)
                privacy.Properties[name] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = [JsonValue.Create("public")!, JsonValue.Create("private")!],
                };
            return;
        }
        if (context.Type != typeof(UpdateProfileRequest) || schema is not OpenApiSchema request) return;
        request.Type = JsonSchemaType.Object;
        request.Required = new HashSet<string>();
        request.Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["username"] = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 3, MaxLength = 20,
                Pattern = "^[a-zA-Z0-9_]{3,20}$", Description = "Opcional. Omitir conserva el username actual." },
            ["bio"] = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Null, MaxLength = 300,
                Description = "Opcional. Omitir conserva la bio; null o texto vacío la elimina. Límite tras saneamiento." },
            ["premiumTheme"] = new OpenApiSchema { Type = JsonSchemaType.String,
                Enum = PremiumThemes.Options.Select(theme => (JsonNode)JsonValue.Create(theme)!).ToArray(),
                Description = "Opcional. Requiere Premium vigente. Omitir conserva el tema guardado." },
        };
    }

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.MethodInfo.DeclaringType != typeof(UsersController) || operation.Responses is not { } responses) return;
        if (context.MethodInfo.Name == nameof(UsersController.Get) && responses.TryGetValue("200", out var profileResponse) &&
            profileResponse.Content is { } profileContent)
            foreach (var media in profileContent.Values)
                media.Schema = new OpenApiSchema
                {
                    OneOf = [context.SchemaGenerator.GenerateSchema(typeof(ProfileDto), context.SchemaRepository),
                        context.SchemaGenerator.GenerateSchema(typeof(RestrictedProfileDto), context.SchemaRepository)],
                };
        if (context.MethodInfo.Name == nameof(UsersController.Search) && operation.Parameters is { } parameters)
            foreach (var parameter in parameters.OfType<OpenApiParameter>())
            {
                if (string.Equals(parameter.Name, "q", StringComparison.OrdinalIgnoreCase))
                {
                    parameter.Required = true;
                    parameter.Description = "2–50 caracteres Unicode tras recortar; % y _ se buscan literalmente.";
                    parameter.Schema = new OpenApiSchema { Type = JsonSchemaType.String, MinLength = 2, MaxLength = 50 };
                }
                else if (parameter.Schema is OpenApiSchema paging && parameter.Name is "page" or "pageSize")
                {
                    paging.Minimum = "1";
                    paging.Default = JsonValue.Create(parameter.Name == "page" ? 1 : 20);
                    if (parameter.Name == "pageSize") paging.Maximum = "20";
                }
            }
        if (context.MethodInfo.Name == nameof(UsersController.Friends) && operation.Parameters is { } friendParameters)
            foreach (var parameter in friendParameters.OfType<OpenApiParameter>())
                if (parameter.Name is "page" or "pageSize" && parameter.Schema is OpenApiSchema paging)
                {
                    paging.Minimum = "1";
                    paging.Default = JsonValue.Create(parameter.Name == "page" ? 1 : 20);
                    if (parameter.Name == "pageSize") paging.Maximum = "50";
                }
        if (operation.RequestBody?.Content is { } content)
            foreach (var media in content.Values)
                media.Example = JsonNode.Parse(context.MethodInfo.Name == nameof(UsersController.UpdatePrivacy)
                    ? """{"visibility":"private"}"""
                    : """{"username":"gamer_nuevo","bio":"Me gustan los RPG 🎮"}""");
        if (responses.TryGetValue("429", out var response) && response is OpenApiResponse limited)
        {
            limited.Description = "rate_limited: demasiadas solicitudes.";
            limited.Headers ??= new Dictionary<string, IOpenApiHeader>();
            limited.Headers["Retry-After"] = new OpenApiHeader
            {
                Description = "Segundos hasta poder reintentar.", Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
            };
        }
    }
}
