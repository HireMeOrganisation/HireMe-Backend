using HireMe.Attributes;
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

        var prefix = GetFirstPathSegment(context.Request.Path).ToLowerInvariant();

        var (mustBeOp, mustBeAuthenticated, skip) = prefix switch
        {
            "swagger" => (false, false, false),
            "hangfire" => (true, true, false),
            _ => (false, true, true)
        };

        if (!skip)
        {
            if(!mustBeAuthenticated)
            {
                await _next(context);
                return;
            }

            if (!await AuthCheck(context, requestDataService, mustBeOp))
                return;

            if (prefix == "hangfire")
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.Remove("X-Frame-Options");
                    return Task.CompletedTask;
                });
            }

            await _next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        var isAnonymousEndpoint = endpoint?.Metadata.GetMetadata<AllowAnonymousAttribute>() is not null;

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

    /// <summary>
    /// Extracts the first segment of the provided path, which is typically used to determine the base route of the request.
    /// For example, given a path of "/api/users/123", this method will return "api".
    /// </summary>
    /// <param name="path">The <see cref="PathString"/> representing the request path.</param>
    /// <returns>The first segment of the path as a string, or an empty string if the path is empty or only contains slashes.</returns>
    private static string GetFirstPathSegment(PathString path)
    {
        var span = path.Value.AsSpan().TrimStart('/');
        if (span.IsEmpty)
            return string.Empty;

        var slashIndex = span.IndexOf('/');
        return (slashIndex >= 0 ? span[..slashIndex] : span).ToString();
    }
}