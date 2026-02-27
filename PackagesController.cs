using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NuGetIntelligence.API.DTOs;
using NuGetIntelligence.API.Services;

namespace NuGetIntelligence.API.Controllers
{
    /// <summary>NuGet Package Intelligence — main endpoints.</summary>
    [ApiController]
    [Route("api/v1/[controller]")]
    [EnableRateLimiting("api")]
    [Produces("application/json")]
    public class PackagesController : ControllerBase
    {
        private readonly IPackageIntelligenceService _service;
        private readonly ILogger<PackagesController> _logger;

        public PackagesController(IPackageIntelligenceService service, ILogger<PackagesController> logger)
        {
            _service = service;
            _logger  = logger;
        }

        // ────────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Search NuGet packages or describe your need in plain English.
        /// </summary>
        /// <remarks>
        /// Supports both:
        /// - **Direct search**: `"Serilog"`, `"Microsoft.EntityFrameworkCore"`
        /// - **Natural language**: `"I need JWT auth with refresh tokens"`, `"background job processing"`
        ///
        /// AI-powered matching resolves natural language to the best matching packages.
        /// </remarks>
        [HttpPost("search")]
        [ProducesResponseType(typeof(PackageSearchResponse), 200)]
        [ProducesResponseType(typeof(ApiErrorResponse), 400)]
        [ProducesResponseType(typeof(ApiErrorResponse), 429)]
        public async Task<IActionResult> Search(
            [FromBody] PackageSearchRequest request,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(request.Query))
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "Query cannot be empty."));

            if (request.MaxResults is < 1 or > 20)
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "MaxResults must be between 1 and 20."));

            _logger.LogInformation("Search request: {Query} | Framework: {TFM}", request.Query, request.DotNetVersion);

            var result = await _service.SearchAsync(request, ct);
            return Ok(result);
        }

        // ────────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Deep-dive analysis of a specific package: health, compatibility, vulnerabilities, AI summary, and wiring code.
        /// </summary>
        [HttpGet("{packageId}/analyze")]
        [ProducesResponseType(typeof(PackageAnalysisResponse), 200)]
        [ProducesResponseType(typeof(ApiErrorResponse), 404)]
        public async Task<IActionResult> Analyze(
            [FromRoute] string packageId,
            [FromQuery] string? version = null,
            [FromQuery] string dotNetVersion = "net8.0",
            CancellationToken ct = default)
        {
            try
            {
                var result = await _service.AnalyzeAsync(
                    new PackageAnalysisRequest(packageId, version, dotNetVersion), ct);
                return Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new ApiErrorResponse("NOT_FOUND", ex.Message));
            }
        }

        // ────────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Compare multiple packages side-by-side with an AI verdict on which to choose.
        /// </summary>
        [HttpPost("compare")]
        [ProducesResponseType(typeof(PackageCompareResponse), 200)]
        [ProducesResponseType(typeof(ApiErrorResponse), 400)]
        public async Task<IActionResult> Compare(
            [FromBody] PackageCompareRequest request,
            CancellationToken ct)
        {
            if (request.PackageIds == null || request.PackageIds.Count < 2)
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "Provide at least 2 package IDs to compare."));

            if (request.PackageIds.Count > 5)
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "Maximum 5 packages per comparison."));

            var result = await _service.CompareAsync(request, ct);
            return Ok(result);
        }

        // ────────────────────────────────────────────────────────────────────────
        /// <summary>
        /// Generate complete, production-ready wiring/setup code for a package.
        /// Returns multiple code files (Program.cs, config snippets, example classes).
        /// </summary>
        [HttpPost("generate-code")]
        [ProducesResponseType(typeof(CodeGenerationResponse), 200)]
        [ProducesResponseType(typeof(ApiErrorResponse), 400)]
        public async Task<IActionResult> GenerateCode(
            [FromBody] CodeGenerationRequest request,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(request.PackageId))
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "PackageId is required."));

            if (string.IsNullOrWhiteSpace(request.PackageVersion))
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "PackageVersion is required."));

            var validTypes = new[] { "webapi", "worker", "blazor", "console" };
            if (!validTypes.Contains(request.ProjectType.ToLower()))
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST",
                    $"ProjectType must be one of: {string.Join(", ", validTypes)}"));

            var result = await _service.GenerateCodeAsync(request, ct);
            return Ok(result);
        }

        // ────────────────────────────────────────────────────────────────────────
        /// <summary>Convenience shortcut: search + analyze top result in one call.</summary>
        [HttpGet("quick-lookup")]
        [ProducesResponseType(typeof(PackageAnalysisResponse), 200)]
        [ProducesResponseType(typeof(ApiErrorResponse), 404)]
        public async Task<IActionResult> QuickLookup(
            [FromQuery] string packageId,
            [FromQuery] string dotNetVersion = "net8.0",
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(packageId))
                return BadRequest(new ApiErrorResponse("INVALID_REQUEST", "packageId query param is required."));

            try
            {
                var result = await _service.AnalyzeAsync(
                    new PackageAnalysisRequest(packageId, null, dotNetVersion), ct);
                return Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new ApiErrorResponse("NOT_FOUND", ex.Message));
            }
        }
    }
}
