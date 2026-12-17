using System.Text.Json;
using DIAutowire.Extensions;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.PostgreSql;
using HireMe.Data.Context;
using HireMe.Helpers;
using HireMe.Middlewares;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using RestSharp.Extensions.DependencyInjection;
using RestSharp.Serializers.NewtonsoftJson;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<IAppDbContext, AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddRestClient(
    "Cloudflare",
    options =>
    {
        options.BaseUrl = new Uri(
            builder.Configuration["Turnstile:Url"]
            ?? "https://challenges.cloudflare.com/turnstile/v0/siteverify");
    },
    serialization => serialization.UseNewtonsoftJson());

// Register FluentEmail unconditionally so EmailService can be constructed when email is disabled
// (its methods already no-op when Email:Enable is false). Only wire up SMTP when enabled.
var fluentEmailBuilder = builder.Services.AddFluentEmail(
    builder.Configuration["Email:Address"] ?? "noreply@localhost", "HireMe!");
if (builder.Configuration.GetValue<bool>("Email:Enable"))
{
    fluentEmailBuilder.AddSmtpSender(builder.Configuration["Email:SmtpServer"],
        builder.Configuration.GetValue<int>("Email:SmtpPort"),
        builder.Configuration["Email:Address"],
        builder.Configuration["Email:Password"]);
}

builder.Services.AddHangfire(configuration =>
    configuration.UsePostgreSqlStorage(options =>
    {
        options.UseNpgsqlConnection(builder.Configuration.GetConnectionString("HangfireConnection"));
    }));
builder.Services.AddHangfireServer();

builder.Services.AddControllers();
builder.Services.AddHttpClient();
builder.Services.DIAutowire();

builder.Services.AddHttpContextAccessor();

builder.Services.AddSwaggerGen();

var app = builder.Build();

// Honor X-Forwarded-* headers from reverse proxies (e.g. Caddy in Docker) so the original scheme,
// host and client IP are visible to HTTPS redirection, CORS and logging. The framework only trusts
// loopback proxies by default; clear those lists to trust the reverse proxy container network.
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto |
                       ForwardedHeaders.XForwardedHost,
};
forwardedHeadersOptions.KnownProxies.Clear();
forwardedHeadersOptions.KnownIPNetworks.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

// Configure the HTTP request pipeline.
if (builder.Configuration.GetValue<bool>("EnableSwagger"))
{
    app.UseSwaggerUI();
    app.MapSwagger();
}

// TLS is normally terminated by a reverse proxy in the Docker deployment, so HTTPS redirection is
// opt-in and disabled by default. Only enable it when Kestrel itself serves HTTPS or the proxy
// forwards X-Forwarded-Proto.
if (builder.Configuration.GetValue<bool>("EnableHttpsRedirection"))
{
    app.UseHttpsRedirection();
}

var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>();

app.UseCors(policyBuilder =>
{
    if (allowedOrigins is { Length: > 0 })
    {
        policyBuilder.WithOrigins(allowedOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    }
    else
    {
        policyBuilder.SetIsOriginAllowed(_ => true)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials();
    }
});

app.UseMiddleware<SecurityMiddleware>();

// Serve the built frontend (wwwroot) anonymously on the same origin. Dynamic endpoints (/config.js,
// /healthz) and API route prefixes are excluded so route endpoints and the 404 catch-alls always win
// over a wwwroot file with the same path (the frontend dist ships a placeholder wwwroot/config.js).
app.UseWhen(
    context => CanServeStaticFile(context.Request.Path),
    branch => branch.UseStaticFiles());

app.MapControllers();

// Runtime frontend configuration loaded by index.html before the app bundle.
// Frontend:ApiUrl / Frontend:DefaultLanguage take precedence, with legacy ApiUrl / DefaultLanguage
// as fallbacks. Values are JSON-encoded so the output is always valid JavaScript.
app.MapGet("/config.js", async (HttpContext context, IConfiguration configuration) =>
{
    var apiUrl = configuration["Frontend:ApiUrl"] ?? configuration["ApiUrl"] ?? string.Empty;
    var defaultLanguage = configuration["Frontend:DefaultLanguage"] ?? configuration["DefaultLanguage"] ?? string.Empty;
    var payload = JsonSerializer.Serialize(new { apiUrl, defaultLanguage });

    context.Response.StatusCode = StatusCodes.Status200OK;
    context.Response.Headers["Cache-Control"] = "no-store";
    context.Response.ContentType = "application/javascript; charset=utf-8";
    await context.Response.WriteAsync($"window.__HIREME_CONFIG__ = {payload};", context.RequestAborted);
}).AllowAnonymous();

// Container health probe: 200 while PostgreSQL is reachable, 503 otherwise.
app.MapGet("/healthz", async (IAppDbContext dbContext, HttpContext context) =>
{
    bool canConnect;
    try
    {
        canConnect = await dbContext.Context.Database.CanConnectAsync(context.RequestAborted);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Health check failed: database is unreachable.");
        canConnect = false;
    }

    context.Response.Headers["Cache-Control"] = "no-store";
    return canConnect
        ? Results.Json(new { status = "healthy" }, statusCode: StatusCodes.Status200OK)
        : Results.Json(new { status = "unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

// Unmatched API routes must return 404 instead of falling through to the SPA fallback (index.html).
// Swagger and Hangfire prefixes are included so disabled/dashboard routes never serve the SPA.
// The catch-all endpoints are AllowAnonymous so unknown API paths return 404 (not 401) without auth.
var api404Methods = new[] { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS" };
foreach (var prefix in ApiRoutePrefixes.All.Concat(["swagger", "hangfire"]))
{
    app.MapMethods($"/{prefix}", api404Methods, () => Results.NotFound()).AllowAnonymous();
    app.MapMethods($"/{prefix}/{{**path}}", api404Methods, () => Results.NotFound()).AllowAnonymous();
}

// Serve index.html for client-side SPA routes when the frontend has been copied into wwwroot.
// MapFallbackToFile matches only non-file paths ({*path:nonfile}), so missing assets still 404.
var webRootPath = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (File.Exists(Path.Combine(webRootPath, "index.html")))
{
    app.MapFallbackToFile("index.html").AllowAnonymous();
}

app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = [],
    DashboardTitle = "HireMe Jobs",
    DisplayStorageConnectionString = false,
});

await app.Services.LaunchAutorun();

app.Run();

// wwwroot static files are only served for non-API paths that are not handled by dynamic endpoints.
static bool CanServeStaticFile(PathString path) =>
    !path.StartsWithSegments("/config.js", StringComparison.OrdinalIgnoreCase) &&
    !path.StartsWithSegments("/healthz", StringComparison.OrdinalIgnoreCase) &&
    !path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase) &&
    !path.StartsWithSegments("/hangfire", StringComparison.OrdinalIgnoreCase) &&
    !ApiRoutePrefixes.IsApiPrefix(ApiRoutePrefixes.GetFirstPathSegment(path));
