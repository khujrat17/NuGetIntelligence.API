using Microsoft.Extensions.Options;
using NuGetIntelligence.API.DTOs;
using NuGetIntelligence.API.Models;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

// Alias to resolve NuGetPackageEntry without ambiguity
using NuGetEntry = NuGetIntelligence.API.Models.NuGetPackageEntry;

namespace NuGetIntelligence.API.Services
{
    public interface IPackageIntelligenceService
    {
        Task<PackageSearchResponse> SearchAsync(PackageSearchRequest request, CancellationToken ct = default);
        Task<PackageAnalysisResponse> AnalyzeAsync(PackageAnalysisRequest request, CancellationToken ct = default);
        Task<PackageCompareResponse> CompareAsync(PackageCompareRequest request, CancellationToken ct = default);
        Task<CodeGenerationResponse> GenerateCodeAsync(CodeGenerationRequest request, CancellationToken ct = default);
    }

    public class PackageIntelligenceService : IPackageIntelligenceService
    {
        private readonly INuGetApiService _nuget;
        private readonly IOpenAIService _ai;
        private readonly IPackageAnalyzerService _analyzer;
        private readonly ICompatibilityService _compat;
        private readonly ICodeGeneratorService _codeGen;
        private readonly AppSettings _settings;
        private readonly ILogger<PackageIntelligenceService> _logger;

        public PackageIntelligenceService(
            INuGetApiService nuget,
            IOpenAIService ai,
            IPackageAnalyzerService analyzer,
            ICompatibilityService compat,
            ICodeGeneratorService codeGen,
            IOptions<AppSettings> settings,
            ILogger<PackageIntelligenceService> logger)
        {
            _nuget    = nuget;
            _ai       = ai;
            _analyzer = analyzer;
            _compat   = compat;
            _codeGen  = codeGen;
            _settings = settings.Value;
            _logger   = logger;
        }

        // ════════════════════════════════════════════════════════════════════════
        // SEARCH / RECOMMEND
        // ════════════════════════════════════════════════════════════════════════

        public async Task<PackageSearchResponse> SearchAsync(
            PackageSearchRequest request, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();
            var isNatural = IsNaturalLanguage(request.Query);
            string? aiInsight = null;
            var entries = new List<NuGetEntry>();

            if (isNatural && _settings.EnableAIRecommendations)
            {
                // AI resolves natural language → package IDs → NuGet lookup
                var aiJson = await _ai.GetPackageRecommendationsAsync(
                    request.Query, request.DotNetVersion, ct);

                var packageIds = ParsePackageIdList(aiJson);

                _logger.LogInformation("AI recommended {Count} packages for: {Query}",
                    packageIds.Count, request.Query);

                var tasks = packageIds
                    .Take(request.MaxResults)
                    .Select(id => _nuget.GetPackageAsync(id, ct));

                var results = await Task.WhenAll(tasks);

                entries = results
                    .Where(r => r != null)
                    .Cast<NuGetEntry>()
                    .ToList();

                aiInsight = "Based on your request, I identified " + entries.Count
                          + " relevant package(s). Packages are ordered by recommendation strength.";
            }
            else
            {
                // Direct NuGet keyword search
                var result = await _nuget.SearchPackagesAsync(
                    request.Query, request.MaxResults, request.IncludePrerelease, ct);
                entries = result.Data;
            }

            var summaries = new List<PackageSummary>();

            foreach (var entry in entries.Take(request.MaxResults))
            {
                var health  = _analyzer.AnalyzeHealth(entry, entry.Published);
                var details = await _nuget.GetPackageDetailsAsync(entry.Id, null, ct);
                var compat  = _compat.Check(
                    details?.DependencyGroups ?? new List<NuGetDependencyGroup>(),
                    request.DotNetVersion);

                string? snippet = null;
                if (request.GenerateWiringCode)
                {
                    snippet = BuildQuickSnippet(entry.Id, entry.Version);
                }

                summaries.Add(new PackageSummary(
                    Id:                entry.Id,
                    LatestVersion:     entry.Version,
                    Description:       Truncate(entry.Description, 200),
                    TotalDownloads:    entry.TotalDownloads,
                    LastPublished:     entry.Published,
                    ProjectUrl:        entry.ProjectUrl,
                    Tags:              entry.Tags,
                    Health:            health,
                    Compatibility:     compat,
                    WiringCodeSnippet: snippet
                ));
            }

            sw.Stop();

            return new PackageSearchResponse(
                Query:           request.Query,
                IsNaturalLanguage: isNatural,
                Recommendations: summaries,
                AiInsight:       aiInsight,
                ElapsedMs:       sw.Elapsed.TotalMilliseconds
            );
        }

        // ════════════════════════════════════════════════════════════════════════
        // DEEP ANALYSIS
        // ════════════════════════════════════════════════════════════════════════

        public async Task<PackageAnalysisResponse> AnalyzeAsync(
            PackageAnalysisRequest request, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();

            var details = await _nuget.GetPackageDetailsAsync(request.PackageId, request.Version, ct);
            if (details == null)
                throw new KeyNotFoundException("Package '" + request.PackageId + "' not found on NuGet.");

            var entry = await _nuget.GetPackageAsync(request.PackageId, ct);

            var fakeEntry = new NuGetEntry
            {
                Id           = request.PackageId,
                IsDeprecated = details.IsDeprecated,
                Deprecation  = details.Deprecation
            };

            var health = _analyzer.AnalyzeHealth(entry ?? fakeEntry, details.Published);
            var compat = _compat.Check(details.DependencyGroups, request.DotNetVersion);
            var vulns  = _analyzer.CheckVulnerabilities(details.Id, details.Version);

            var dependencies = details.DependencyGroups
                .SelectMany(dg => dg.Dependencies.Select(d =>
                    new DependencyInfo(d.Id, d.Range, dg.TargetFramework)))
                .ToList();

            // Fire AI summary
            var summaryTask = _ai.GetPackageSummaryAsync(
                details.Id,
                details.Version,
                details.Description ?? string.Empty,
                entry?.Tags ?? new List<string>(),
                ct);

            var wiringCode = BuildQuickSnippet(details.Id, details.Version);
            var aiSummary  = await summaryTask;

            sw.Stop();

            return new PackageAnalysisResponse(
                Id:               details.Id,
                Version:          details.Version,
                Description:      details.Description ?? string.Empty,
                Authors:          details.Authors,
                License:          details.LicenseExpression,
                ProjectUrl:       details.ProjectUrl,
                RepositoryUrl:    details.RepositoryUrl,
                TotalDownloads:   details.TotalDownloads,
                VersionDownloads: 0,
                Published:        details.Published,
                LastPublished:    entry?.Published,
                Tags:             entry?.Tags ?? new List<string>(),
                Dependencies:     dependencies,
                Health:           health,
                Compatibility:    compat,
                Vulnerabilities:  vulns,
                AiSummary:        aiSummary,
                WiringCode:       wiringCode,
                ElapsedMs:        sw.Elapsed.TotalMilliseconds
            );
        }

        // ════════════════════════════════════════════════════════════════════════
        // COMPARE
        // ════════════════════════════════════════════════════════════════════════

        public async Task<PackageCompareResponse> CompareAsync(
            PackageCompareRequest request, CancellationToken ct = default)
        {
            var sw = Stopwatch.StartNew();

            var tasks = request.PackageIds.Select(async id =>
            {
                var entry   = await _nuget.GetPackageAsync(id, ct);
                var details = await _nuget.GetPackageDetailsAsync(id, null, ct);
                return (id, entry, details);
            });

            var results  = await Task.WhenAll(tasks);
            var contexts = new List<string>();
            var items    = new List<PackageCompareItem>();

            foreach (var (id, entry, details) in results)
            {
                if (entry == null) continue;

                var health    = _analyzer.AnalyzeHealth(entry, entry.Published);
                var compat    = _compat.Check(
                    details?.DependencyGroups ?? new List<NuGetDependencyGroup>(),
                    request.DotNetVersion);
                var daysSince = (DateTimeOffset.UtcNow - (entry.Published ?? DateTimeOffset.UtcNow)).Days;

                // Composite score: downloads (40) + freshness (30) + health (30)
                var dlScore     = Math.Min(40, (int)(entry.TotalDownloads / 10_000_000.0 * 40));
                var freshScore  = Math.Max(0, 30 - (daysSince / 30));
                var healthScore = (int)(health.MaintenanceScore * 30);
                var score       = Math.Min(100, dlScore + freshScore + healthScore);

                contexts.Add(entry.Description + " — Downloads: " + entry.TotalDownloads.ToString("N0"));

                items.Add(new PackageCompareItem(
                    Id:            entry.Id,
                    Version:       entry.Version,
                    TotalDownloads: entry.TotalDownloads,
                    LastPublished: entry.Published,
                    Health:        health,
                    Compatibility: compat,
                    Score:         score
                ));
            }

            var verdict = await _ai.GetComparisonVerdictAsync(request.PackageIds, contexts, ct);
            sw.Stop();

            return new PackageCompareResponse(
                Packages:  items.OrderByDescending(i => i.Score).ToList(),
                AiVerdict: verdict,
                ElapsedMs: sw.Elapsed.TotalMilliseconds
            );
        }

        // ════════════════════════════════════════════════════════════════════════
        // CODE GENERATION
        // ════════════════════════════════════════════════════════════════════════

        public async Task<CodeGenerationResponse> GenerateCodeAsync(
            CodeGenerationRequest request, CancellationToken ct = default)
        {
            var (files, steps, notes) = await _codeGen.GenerateAsync(
                request.PackageId,
                request.PackageVersion,
                request.ProjectType,
                request.DotNetVersion,
                request.Options,
                ct);

            return new CodeGenerationResponse(
                PackageId:      request.PackageId,
                PackageVersion: request.PackageVersion,
                ProjectType:    request.ProjectType,
                Files:          files,
                Steps:          steps,
                Notes:          notes
            );
        }

        // ════════════════════════════════════════════════════════════════════════
        // PRIVATE HELPERS
        // ════════════════════════════════════════════════════════════════════════

        private static bool IsNaturalLanguage(string query)
        {
            if (!query.Contains(' ')) return false;
            var nlWords = new[] { "need", "want", "for", "with", "auth", "using", "handle", "implement", "build", "i " };
            return nlWords.Any(w => query.Contains(w, StringComparison.OrdinalIgnoreCase));
        }

        private static List<string> ParsePackageIdList(string json)
        {
            try
            {
                var clean = json.Trim()
                    .Replace("```json", string.Empty)
                    .Replace("```", string.Empty)
                    .Trim();
                return JsonSerializer.Deserialize<List<string>>(clean) ?? new List<string>();
            }
            catch
            {
                // Fallback: regex-extract quoted identifiers
                return Regex.Matches(json, @"""([A-Za-z0-9\.\-]+)""")
                    .Select(m => m.Groups[1].Value)
                    .Distinct()
                    .ToList();
            }
        }

        private static string BuildQuickSnippet(string packageId, string version)
        {
            return "// Install:\n" +
                   "dotnet add package " + packageId + " --version " + version + "\n\n" +
                   "// Or in .csproj:\n" +
                   "<PackageReference Include=\"" + packageId + "\" Version=\"" + version + "\" />";
        }

        private static string Truncate(string? s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s[..max] + "…";
        }
    }
}
