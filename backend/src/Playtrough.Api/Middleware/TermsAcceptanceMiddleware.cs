using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Middleware;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class AllowWithoutTermsAttribute : Attribute;

internal sealed class TermsAcceptanceMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, TermsService terms)
    {
        var endpoint = context.GetEndpoint();
        if (terms.Version is not null && endpoint is not null
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
            && endpoint.Metadata.GetMetadata<AllowWithoutTermsAttribute>() is null
            && JwtHubUserIdProvider.GetUserId(context.User) is { } subject
            && await terms.RequiredVersionAsync(int.Parse(subject, CultureInfo.InvariantCulture), context.RequestAborted) is { } version)
        {
            context.Response.Headers.CacheControl = "no-store";
            await Results.Problem(statusCode: 403, title: "Aceptá los Términos y Condiciones vigentes.",
                extensions: new Dictionary<string, object?> { ["code"] = "terms_required", ["requiredTermsVersion"] = version })
                .ExecuteAsync(context);
            return;
        }
        await next(context);
    }
}
