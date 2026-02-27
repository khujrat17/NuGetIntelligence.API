namespace NuGetIntelligence.API.DTOs
{
    // ─── REQUEST DTOs ───────────────────────────────────────────────────────────

    /// <summary>Search by package name or natural language description.</summary>
    public record PackageSearchRequest(
        string Query,                        // e.g. "Newtonsoft.Json" or "I need JWT auth with refresh tokens"
        string DotNetVersion = "net8.0",     // Target framework moniker
        int MaxResults = 5,
        bool IncludePrerelease = false,
        bool GenerateWiringCode = true,
        string? ProjectType = null           // "webapi" | "worker" | "blazor" | "console"
    );

    /// <summary>Analyse a specific package in depth.</summary>
    public record PackageAnalysisRequest(
        string PackageId,
        string? Version = null,              // null = latest
        string DotNetVersion = "net8.0"
    );

    /// <summary>Compare multiple packages side-by-side.</summary>
    public record PackageCompareRequest(
        List<string> PackageIds,
        string DotNetVersion = "net8.0"
    );

    /// <summary>Generate wiring/boilerplate code for a package.</summary>
    public record CodeGenerationRequest(
        string PackageId,
        string PackageVersion,
        string DotNetVersion = "net8.0",
        string ProjectType = "webapi",       // "webapi" | "worker" | "blazor" | "console"
        Dictionary<string, string>? Options = null // extra hints passed to AI
    );

    // ─── RESPONSE DTOs ──────────────────────────────────────────────────────────

    public record PackageSearchResponse(
        string Query,
        bool IsNaturalLanguage,
        List<PackageSummary> Recommendations,
        string? AiInsight,                   // AI-generated summary of why these packages
        double ElapsedMs
    );

    public record PackageSummary(
        string Id,
        string LatestVersion,
        string Description,
        long TotalDownloads,
        DateTimeOffset? LastPublished,
        string? ProjectUrl,
        List<string> Tags,
        HealthStatus Health,
        CompatibilityResult Compatibility,
        string? WiringCodeSnippet          // optional short snippet
    );

    public record PackageAnalysisResponse(
        string Id,
        string Version,
        string Description,
        string? Authors,
        string? License,
        string? ProjectUrl,
        string? RepositoryUrl,
        long TotalDownloads,
        long VersionDownloads,
        DateTimeOffset? Published,
        DateTimeOffset? LastPublished,
        List<string> Tags,
        List<DependencyInfo> Dependencies,
        HealthStatus Health,
        CompatibilityResult Compatibility,
        VulnerabilityInfo Vulnerabilities,
        string? AiSummary,
        string? WiringCode,
        double ElapsedMs
    );

    public record PackageCompareResponse(
        List<PackageCompareItem> Packages,
        string? AiVerdict,                   // "We recommend X because..."
        double ElapsedMs
    );

    public record PackageCompareItem(
        string Id,
        string Version,
        long TotalDownloads,
        DateTimeOffset? LastPublished,
        HealthStatus Health,
        CompatibilityResult Compatibility,
        int Score                           // 0-100 composite
    );

    public record CodeGenerationResponse(
        string PackageId,
        string PackageVersion,
        string ProjectType,
        List<CodeFile> Files,
        List<string> Steps,
        string? Notes
    );

    public record CodeFile(
        string FileName,
        string Language,
        string Content,
        string Purpose
    );

    // ─── SHARED MODELS ──────────────────────────────────────────────────────────

    public record HealthStatus(
        HealthLevel Level,           // Healthy | Warning | Deprecated | Abandoned
        int DaysSinceLastUpdate,
        bool IsDeprecated,
        bool IsAbandoned,
        string? DeprecationMessage,
        string? ReplacementPackage,
        double MaintenanceScore      // 0-1
    );

    public enum HealthLevel { Healthy, Warning, Deprecated, Abandoned }

    public record CompatibilityResult(
        bool IsCompatible,
        string TargetFramework,
        List<string> SupportedFrameworks,
        string? CompatibilityNote
    );

    public record DependencyInfo(
        string PackageId,
        string VersionRange,
        string TargetFramework
    );

    public record VulnerabilityInfo(
        bool HasKnownVulnerabilities,
        int VulnerabilityCount,
        List<string> Advisories
    );

    // ─── API ERROR ───────────────────────────────────────────────────────────────

    public record ApiErrorResponse(
        string Error,
        string Message,
        string? Detail = null,
        string? TraceId = null
    );
}

// ─── SETTINGS MODELS ────────────────────────────────────────────────────────
namespace NuGetIntelligence.API.Models
{
    public class AppSettings
    {
        public List<string> ApiKeys { get; set; } = new();
        public int CacheDurationMinutes { get; set; } = 60;
        public int MaxPackagesPerRequest { get; set; } = 10;
        public bool EnableAIRecommendations { get; set; } = true;
    }

    public class OpenAISettings
    {
        public string ApiKey { get; set; } = "";
        public string Model { get; set; } = "gpt-4o";
        public int MaxTokens { get; set; } = 2000;
        public double Temperature { get; set; } = 0.3;
        public string SystemPrompt { get; set; } = "";
    }

    // NuGet API response shapes
    public class NuGetSearchResult
    {
        public int TotalHits { get; set; }
        public List<NuGetPackageEntry> Data { get; set; } = new();
    }

    public class NuGetPackageEntry
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public string Description { get; set; } = "";
        public long TotalDownloads { get; set; }
        public DateTimeOffset? Published { get; set; }
        public string? ProjectUrl { get; set; }
        public List<string> Tags { get; set; } = new();
        public List<string> Authors { get; set; } = new();
        public List<string> Owners { get; set; } = new();
        public bool IsDeprecated { get; set; }
        public NuGetDeprecationInfo? Deprecation { get; set; }
        public List<NuGetVersionInfo> Versions { get; set; } = new();
    }

    public class NuGetVersionInfo
    {
        public string Version { get; set; } = "";
        public long Downloads { get; set; }
    }

    public class NuGetDeprecationInfo
    {
        public string Message { get; set; } = "";
        public NuGetAlternatePackage? AlternatePackage { get; set; }
    }

    public class NuGetAlternatePackage
    {
        public string Id { get; set; } = "";
        public string VersionRange { get; set; } = "";
    }

    public class NuGetRegistrationLeaf
    {
        public string Id { get; set; } = "";
        public string Version { get; set; } = "";
        public string Description { get; set; } = "";
        public string? Authors { get; set; }
        public string? ProjectUrl { get; set; }
        public string? LicenseExpression { get; set; }
        public string? RepositoryUrl { get; set; }
        public DateTimeOffset? Published { get; set; }
        public bool IsDeprecated { get; set; }
        public NuGetDeprecationInfo? Deprecation { get; set; }
        public List<NuGetDependencyGroup> DependencyGroups { get; set; } = new();
        public long TotalDownloads { get; set; }
    }

    public class NuGetDependencyGroup
    {
        public string TargetFramework { get; set; } = "";
        public List<NuGetDependency> Dependencies { get; set; } = new();
    }

    public class NuGetDependency
    {
        public string Id { get; set; } = "";
        public string Range { get; set; } = "";
    }
}
