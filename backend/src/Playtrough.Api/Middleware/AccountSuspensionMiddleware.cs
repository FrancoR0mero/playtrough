using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Playtrough.Api.Dtos.Reports;
using Playtrough.Api.Hubs;
using Playtrough.Api.Services.Implementations;

namespace Playtrough.Api.Middleware;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class AllowWhileSuspendedAttribute : Attribute;

internal sealed class AccountSuspensionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SanctionAccess access)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is not null && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
            && endpoint.Metadata.GetMetadata<AllowWhileSuspendedAttribute>() is null
            && JwtHubUserIdProvider.GetUserId(context.User) is { } subject
            && await access.FindAsync(int.Parse(subject, CultureInfo.InvariantCulture), context.RequestAborted) is { } suspension)
        {
            context.Response.Headers.CacheControl = "no-store";
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: AccountSuspension.Title,
                extensions: suspension.Details()).ExecuteAsync(context);
            return;
        }
        await next(context);
    }
}
