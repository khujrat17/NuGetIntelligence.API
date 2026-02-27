using Microsoft.Extensions.Options;
using NuGetIntelligence.API.DTOs;
using NuGetIntelligence.API.Models;
using System.Net;
using System.Text.Json;

namespace NuGetIntelligence.API.Middleware
{
    // ═══════════════════════════════════════════════════════════════════════════
    // API KEY AUTHENTICATION MIDDLEWARE
    // ═══════════════════════════════════════════════════════════════════════════

    public class ApiKeyMiddleware
    {
        private const string ApiKeyHeader = "X-API-Key";
        private readonly RequestDelegate _next;
        private readonly AppSettings _settings;
        private readonly ILogger<ApiKeyMiddleware> _logger;

        // Paths that don't require an API key
        private static readonly HashSet<string> PublicPaths = new(StringComparer.OrdinalIgnoreCase)
        {
            "/health", "/swagger", "/swagger/index.html",
            "/swagger/v1/swagger.json", "/"
        };

        public ApiKeyMiddleware(RequestDelegate next, IOptions<AppSettings> settings, ILogger<ApiKeyMiddleware> logger)
        {
            _next = next;
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var path = context.Request.Path.Value ?? "";

            // Skip auth for public paths and swagger
            if (PublicPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                await _next(context);
                return;
            }

            // If no API keys are configured → open mode (dev/local)
            if (_settings.ApiKeys == null || _settings.ApiKeys.Count == 0)
            {
                _logger.LogWarning("No API keys configured — running in open/dev mode.");
                await _next(context);
                return;
            }

            if (!context.Request.Headers.TryGetValue(ApiKeyHeader, out var extractedKey))
            {
                _logger.LogWarning("Request missing API key from {IP}", context.Connection.RemoteIpAddress);
                context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
                await WriteJsonAsync(context, new ApiErrorResponse(
                    "UNAUTHORIZED",
                    $"API key required. Include '{ApiKeyHeader}' header."));
                return;
            }

            if (!_settings.ApiKeys.Contains(extractedKey.ToString()))
            {
                _logger.LogWarning("Invalid API key attempt from {IP}", context.Connection.RemoteIpAddress);
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                await WriteJsonAsync(context, new ApiErrorResponse("FORBIDDEN", "Invalid API key."));
                return;
            }

            await _next(context);
        }

        private static async Task WriteJsonAsync(HttpContext context, object payload)
        {
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // GLOBAL EXCEPTION HANDLING MIDDLEWARE
    // ═══════════════════════════════════════════════════════════════════════════

    public class ExceptionHandlingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ExceptionHandlingMiddleware> _logger;

        public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            // TaskCanceledException is a subclass of OperationCanceledException —
            // it MUST be caught first, otherwise the base catch swallows it.
            catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
            {
                // HttpClient timeout (e.g. NuGet / OpenAI call took too long)
                _logger.LogError(ex, "Upstream request timed out.");
                await WriteError(context, 504, "TIMEOUT", "An upstream request timed out.");
            }
            catch (TaskCanceledException)
            {
                // Client disconnected mid-request (no response to write)
                _logger.LogInformation("Request was cancelled by the client.");
                context.Response.StatusCode = 499;
            }
            catch (OperationCanceledException)
            {
                // Cancellation token signalled server-side (e.g. app shutdown)
                _logger.LogInformation("Operation was cancelled.");
                context.Response.StatusCode = 499;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "External HTTP call failed.");
                await WriteError(context, 502, "EXTERNAL_SERVICE_ERROR",
                    "An upstream service (NuGet/AI provider) returned an error.", ex.Message);
            }
            catch (KeyNotFoundException ex)
            {
                await WriteError(context, 404, "NOT_FOUND", ex.Message);
            }
            catch (ArgumentException ex)
            {
                await WriteError(context, 400, "INVALID_INPUT", ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception for {Method} {Path}",
                    context.Request.Method, context.Request.Path);
                await WriteError(context, 500, "INTERNAL_ERROR",
                    "An unexpected error occurred.",
                    context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment()
                        ? ex.ToString() : null);
            }
        }

        private static async Task WriteError(HttpContext ctx, int status, string code, string message, string? detail = null)
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            var traceId = ctx.TraceIdentifier;
            var payload = new ApiErrorResponse(code, message, detail, traceId);
            await ctx.Response.WriteAsync(
                JsonSerializer.Serialize(payload, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        }
    }
}