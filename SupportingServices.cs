using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NuGetIntelligence.API.DTOs;
using NuGetIntelligence.API.Models;

namespace NuGetIntelligence.API.Services
{
    // ═══════════════════════════════════════════════════════════════════════════
    // CACHE SERVICE
    // ═══════════════════════════════════════════════════════════════════════════

    public interface ICacheService
    {
        T? Get<T>(string key);
        void Set<T>(string key, T value, TimeSpan? duration = null);
        void Remove(string key);
    }

    public class MemoryCacheService : ICacheService
    {
        private readonly IMemoryCache _cache;
        private const int DefaultMinutes = 60;

        public MemoryCacheService(IMemoryCache cache) => _cache = cache;

        public T? Get<T>(string key) => _cache.TryGetValue(key, out T? val) ? val : default;
        public void Set<T>(string key, T value, TimeSpan? duration = null)
            => _cache.Set(key, value, duration ?? TimeSpan.FromMinutes(DefaultMinutes));
        public void Remove(string key) => _cache.Remove(key);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PACKAGE HEALTH ANALYZER
    // ═══════════════════════════════════════════════════════════════════════════

    public interface IPackageAnalyzerService
    {
        HealthStatus AnalyzeHealth(NuGetPackageEntry entry, DateTimeOffset? latestPublished = null);
        VulnerabilityInfo CheckVulnerabilities(string packageId, string version);
    }

    public class PackageAnalyzerService : IPackageAnalyzerService
    {
        // Well-known deprecated/abandoned packages (extend as needed)
        private static readonly HashSet<string> KnownAbandoned = new(StringComparer.OrdinalIgnoreCase)
        {
            "Newtonsoft.Json.Schema",        // use NJsonSchema instead
            "Microsoft.AspNet.WebApi",       // use Microsoft.AspNetCore
            "System.Web.Http",              // legacy
            "EntityFramework",              // use Microsoft.EntityFrameworkCore
        };

        private static readonly Dictionary<string, string> KnownReplacements = new(StringComparer.OrdinalIgnoreCase)
        {
            ["EntityFramework"]  = "Microsoft.EntityFrameworkCore",
            ["Newtonsoft.Json"]  = "System.Text.Json (built-in for .NET 5+)",
            ["RestSharp"]        = "Refit or Microsoft.Extensions.Http",
        };

        public HealthStatus AnalyzeHealth(NuGetPackageEntry entry, DateTimeOffset? latestPublished = null)
        {
            var published = latestPublished ?? entry.Published ?? DateTimeOffset.UtcNow;
            var daysSince = (DateTimeOffset.UtcNow - published).Days;
            var isAbandoned = KnownAbandoned.Contains(entry.Id) || daysSince > 1095; // 3 years
            var isDeprecated = entry.IsDeprecated || entry.Deprecation != null;

            KnownReplacements.TryGetValue(entry.Id, out var replacement);

            var level = isDeprecated ? HealthLevel.Deprecated
                      : isAbandoned  ? HealthLevel.Abandoned
                      : daysSince > 365 ? HealthLevel.Warning
                      : HealthLevel.Healthy;

            var score = level switch
            {
                HealthLevel.Healthy    => Math.Max(0.4, 1.0 - (daysSince / 3650.0)),
                HealthLevel.Warning    => 0.5,
                HealthLevel.Deprecated => 0.2,
                HealthLevel.Abandoned  => 0.1,
                _                      => 0.5
            };

            return new HealthStatus(
                Level: level,
                DaysSinceLastUpdate: daysSince,
                IsDeprecated: isDeprecated,
                IsAbandoned: isAbandoned,
                DeprecationMessage: entry.Deprecation?.Message,
                ReplacementPackage: entry.Deprecation?.AlternatePackage?.Id ?? replacement,
                MaintenanceScore: Math.Round(score, 2)
            );
        }

        public VulnerabilityInfo CheckVulnerabilities(string packageId, string version)
        {
            // In production: integrate with OSS Index API (https://ossindex.sonatype.org/)
            // or GitHub Advisory DB. Here we return a safe placeholder.
            return new VulnerabilityInfo(
                HasKnownVulnerabilities: false,
                VulnerabilityCount: 0,
                Advisories: new List<string>()
            );
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // COMPATIBILITY SERVICE
    // ═══════════════════════════════════════════════════════════════════════════

    public interface ICompatibilityService
    {
        CompatibilityResult Check(List<NuGetDependencyGroup> dependencyGroups, string targetFramework);
        bool IsFrameworkCompatible(string supported, string target);
    }

    public class CompatibilityService : ICompatibilityService
    {
        // Framework hierarchy: newer targets support older libs
        private static readonly Dictionary<string, int> FrameworkOrder = new(StringComparer.OrdinalIgnoreCase)
        {
            ["netstandard1.0"] = 10, ["netstandard1.1"] = 11, ["netstandard1.2"] = 12,
            ["netstandard1.3"] = 13, ["netstandard1.4"] = 14, ["netstandard1.5"] = 15,
            ["netstandard1.6"] = 16, ["netstandard2.0"] = 20, ["netstandard2.1"] = 21,
            ["net5.0"]  = 50, ["net6.0"] = 60, ["net7.0"] = 70,
            ["net8.0"]  = 80, ["net9.0"] = 90,
            ["netcoreapp3.1"] = 31, ["netcoreapp3.0"] = 30,
        };

        public CompatibilityResult Check(List<NuGetDependencyGroup> dependencyGroups, string targetFramework)
        {
            var supported = dependencyGroups
                .Select(dg => NormalizeFramework(dg.TargetFramework))
                .Where(f => !string.IsNullOrEmpty(f))
                .Distinct()
                .ToList();

            // If no dependency groups or a "any" group exists → compatible with everything
            if (!supported.Any() || dependencyGroups.Any(dg => string.IsNullOrEmpty(dg.TargetFramework)))
            {
                return new CompatibilityResult(true, targetFramework, supported,
                    "Package targets all frameworks.");
            }

            var isCompatible = supported.Any(s => IsFrameworkCompatible(s, targetFramework));
            var note = isCompatible
                ? null
                : $"Package does not explicitly support {targetFramework}. Supported: {string.Join(", ", supported)}";

            return new CompatibilityResult(isCompatible, targetFramework, supported, note);
        }

        public bool IsFrameworkCompatible(string supported, string target)
        {
            if (string.Equals(supported, target, StringComparison.OrdinalIgnoreCase)) return true;

            FrameworkOrder.TryGetValue(supported.ToLower(), out var supportedOrder);
            FrameworkOrder.TryGetValue(target.ToLower(), out var targetOrder);

            if (supportedOrder == 0 || targetOrder == 0) return false;

            // netstandard is compatible upward with net5.0+
            if (supported.StartsWith("netstandard", StringComparison.OrdinalIgnoreCase) &&
                target.StartsWith("net", StringComparison.OrdinalIgnoreCase) && targetOrder >= 50)
                return supportedOrder <= 20; // netstandard2.0 works everywhere net5+

            return targetOrder >= supportedOrder;
        }

        private static string NormalizeFramework(string? tfm)
        {
            if (string.IsNullOrEmpty(tfm)) return "";
            return tfm.TrimStart('.').ToLower().Replace("tizen", "");
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // CODE GENERATOR SERVICE
    // ═══════════════════════════════════════════════════════════════════════════

    public interface ICodeGeneratorService
    {
        Task<(List<CodeFile> Files, List<string> Steps, string? Notes)> GenerateAsync(
            string packageId, string version, string projectType,
            string dotNetVersion, Dictionary<string, string>? options,
            CancellationToken ct = default);
    }

    public class CodeGeneratorService : ICodeGeneratorService
    {
        private readonly IOpenAIService _ai;
        private readonly ILogger<CodeGeneratorService> _logger;

        public CodeGeneratorService(IOpenAIService ai, ILogger<CodeGeneratorService> logger)
        {
            _ai = ai;
            _logger = logger;
        }

        public async Task<(List<CodeFile> Files, List<string> Steps, string? Notes)> GenerateAsync(
            string packageId, string version, string projectType,
            string dotNetVersion, Dictionary<string, string>? options, CancellationToken ct = default)
        {
            var aiJson = await _ai.GenerateWiringCodeAsync(packageId, version, projectType, dotNetVersion, options, ct);

            try
            {
                // Strip markdown code fences if AI wrapped in them
                var cleanJson = aiJson
                    .Replace("```json", "").Replace("```", "")
                    .Trim();

                using var doc = System.Text.Json.JsonDocument.Parse(cleanJson);
                var root = doc.RootElement;

                var files = root.GetProperty("files").EnumerateArray()
                    .Select(f => new CodeFile(
                        FileName: f.GetProperty("fileName").GetString() ?? "File.cs",
                        Language: f.TryGetProperty("language", out var lang) ? lang.GetString() ?? "csharp" : "csharp",
                        Content: f.GetProperty("content").GetString() ?? "",
                        Purpose: f.TryGetProperty("purpose", out var p) ? p.GetString() ?? "" : ""))
                    .ToList();

                var steps = root.GetProperty("steps").EnumerateArray()
                    .Select(s => s.GetString() ?? "")
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToList();

                var notes = root.TryGetProperty("notes", out var n) ? n.GetString() : null;

                return (files, steps, notes);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse AI code generation response. Falling back.");
                // Fallback: return raw AI response as a single file
                return (
                    Files: new List<CodeFile>
                    {
                        new CodeFile("Setup.md", "markdown", aiJson, "AI-generated setup instructions")
                    },
                    Steps: new List<string> { $"dotnet add package {packageId}" },
                    Notes: "Note: AI response could not be parsed as structured JSON. Raw content is shown."
                );
            }
        }
    }
}
