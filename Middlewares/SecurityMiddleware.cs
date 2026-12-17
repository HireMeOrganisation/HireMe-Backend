using HireMe.Attributes;
using HireMe.Helpers;
using HireMe.Services.RequestData;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HireMe.Middlewares;

public class SecurityMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IRequestDataService requestDataService)
    {
        //allow options requests to pass through without authentication
        if (context.Request.Method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var prefix = ApiRoutePrefixes.GetFirstPathSegment(context.Request.Path).ToLowerInvariant();

        // Swagger UI and the OpenAPI document are public.
        if (prefix == "swagger")
        {
            await _next(context);
            return;
        }

        // Hangfire dashboard requires an authenticated operator (bearer token or dashboard cookie).
        if (prefix == "hangfire")
        {
            if (!await AuthCheck(context, requestDataService, mustBeOp: true))
                return;

            context.Response.OnStarting(() =>
            {
                context.Response.Headers.Remove("X-Frame-Options");
                return Task.CompletedTask;
            });

            await _next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        var isAnonymousEndpoint = endpoint?.Metadata.GetMetadata<AllowAnonymousAttribute>() is not null;

        // Non-API paths are anonymous: static SPA assets (/assets/* and any file-extension path),
        // SPA client-side routes served by the MapFallbackToFile index.html fallback, /config.js and
        // /healthz. Static files and 404s match no endpoint; the fallback, runtime config and health
        // endpoints are mapped AllowAnonymous. Anything else is still gated below.
        if (!ApiRoutePrefixes.IsApiPrefix(prefix) && (endpoint is null || isAnonymousEndpoint))
        {
            await _next(context);
            return;
        }

        if (isAnonymousEndpoint)
        {
            await _next(context);
            return;
        }

        var isOpRequired = endpoint?.Metadata.GetMetadata<OpRequiredAttribute>() is not null;

        if (!await AuthCheck(context, requestDataService, isOpRequired))
            return;

        await _next(context);
    }

    /// <summary>
    /// Ensures that the current request is authenticated and, if required, that the user has operator privileges.
    /// If the checks fail, the appropriate HTTP status code and message are written to the response
    /// </summary>
    /// <param name="context">The HTTP context of the current request.</param>
    /// <param name="requestDataService">The service used to retrieve request-specific data.</param>
    /// <param name="mustBeOp">Indicates whether the user must have operator privileges.</param>
    /// <returns>True if the request is authorized; otherwise, false.</returns>
    private async Task<bool> AuthCheck(
        HttpContext context,
        IRequestDataService requestDataService,
        bool mustBeOp = false)
    {
        if (!requestDataService.IsAuthenticated)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "Authentication required."
            });

            return false;
        }

        if (mustBeOp && !requestDataService.IsOp)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = "Operator privileges required."
            });

            return false;
        }

        return true;
    }
}
