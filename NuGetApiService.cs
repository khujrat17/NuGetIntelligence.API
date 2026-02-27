using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NuGetIntelligence.API.DTOs;
using NuGetIntelligence.API.Models;
using System.Text.Json;

namespace NuGetIntelligence.API.Services
{
    public interface INuGetApiService
    {
        Task<NuGetSearchResult> SearchPackagesAsync(string query, int take = 10, bool includePrerelease = false, CancellationToken ct = default);
        Task<NuGetPackageEntry?> GetPackageAsync(string packageId, CancellationToken ct = default);
        Task<NuGetRegistrationLeaf?> GetPackageDetailsAsync(string packageId, string? version = null, CancellationToken ct = default);
        Task<List<string>> GetPackageVersionsAsync(string packageId, CancellationToken ct = default);
        Task<bool> PackageExistsAsync(string packageId, CancellationToken ct = default);
    }

    public class NuGetApiService : INuGetApiService
    {
        private readonly HttpClient _http;
        private readonly IMemoryCache _cache;
        private readonly AppSettings _settings;
        private readonly ILogger<NuGetApiService> _logger;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public NuGetApiService(
            HttpClient http,
            IMemoryCache cache,
            IOptions<AppSettings> settings,
            ILogger<NuGetApiService> logger)
        {
            _http = http;
            _cache = cache;
            _settings = settings.Value;
            _logger = logger;
        }

        // ── SEARCH ────────────────────────────────────────────────────────────

        // NuGet API base — always absolute so BaseAddress is never required
        private const string NuGetBase = "https://api.nuget.org";

        public async Task<NuGetSearchResult> SearchPackagesAsync(
            string query, int take = 10, bool includePrerelease = false, CancellationToken ct = default)
        {
            var cacheKey = $"search:{query.ToLower()}:{take}:{includePrerelease}";

            if (_cache.TryGetValue(cacheKey, out NuGetSearchResult? cached) && cached != null)
                return cached;

            var url = $"{NuGetBase}/v3/query?q={Uri.EscapeDataString(query)}&take={take}&prerelease={includePrerelease}&semVerLevel=2.0.0";

            _logger.LogInformation("Searching NuGet for: {Query}", query);

            var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<NuGetSearchResult>(json, _jsonOptions)
                         ?? new NuGetSearchResult();

            _cache.Set(cacheKey, result, TimeSpan.FromMinutes(_settings.CacheDurationMinutes));
            return result;
        }

        // ── GET SINGLE PACKAGE ─────────────────────────────────────────────────

        public async Task<NuGetPackageEntry?> GetPackageAsync(string packageId, CancellationToken ct = default)
        {
            var result = await SearchPackagesAsync(packageId, take: 1, ct: ct);
            return result.Data.FirstOrDefault(p =>
                string.Equals(p.Id, packageId, StringComparison.OrdinalIgnoreCase));
        }

        // ── GET PACKAGE DETAILS (registration leaf) ───────────────────────────

        public async Task<NuGetRegistrationLeaf?> GetPackageDetailsAsync(
            string packageId, string? version = null, CancellationToken ct = default)
        {
            var cacheKey = $"details:{packageId.ToLower()}:{version ?? "latest"}";

            if (_cache.TryGetValue(cacheKey, out NuGetRegistrationLeaf? cached) && cached != null)
                return cached;

            // Get the registration index to find the right page/leaf
            var versions = await GetPackageVersionsAsync(packageId, ct);
            var targetVersion = version ?? versions.LastOrDefault();
            if (targetVersion == null) return null;

            // Try NuGet flat container API for package metadata
            var url = $"https://api.nuget.org/v3/registration5-gz-semver2/{packageId.ToLower()}/{targetVersion.ToLower()}.json";

            try
            {
                var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) return null;

                var json = await resp.Content.ReadAsStringAsync(ct);
                var leaf = JsonSerializer.Deserialize<NuGetRegistrationLeaf>(json, _jsonOptions);

                if (leaf != null)
                {
                    // Enrich with downloads from search
                    var entry = await GetPackageAsync(packageId, ct);
                    if (entry != null)
                    {
                        leaf.TotalDownloads = entry.TotalDownloads;
                        leaf.IsDeprecated = entry.IsDeprecated;
                        leaf.Deprecation = entry.Deprecation;
                    }

                    _cache.Set(cacheKey, leaf, TimeSpan.FromMinutes(_settings.CacheDurationMinutes));
                }

                return leaf;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get details for {PackageId} v{Version}", packageId, targetVersion);
                return null;
            }
        }

        // ── GET VERSIONS ──────────────────────────────────────────────────────

        public async Task<List<string>> GetPackageVersionsAsync(string packageId, CancellationToken ct = default)
        {
            var cacheKey = $"versions:{packageId.ToLower()}";

            if (_cache.TryGetValue(cacheKey, out List<string>? cached) && cached != null)
                return cached;

            var url = $"https://api.nuget.org/v3-flatcontainer/{packageId.ToLower()}/index.json";

            try
            {
                var resp = await _http.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode) return new();

                var json = await resp.Content.ReadAsStringAsync(ct);
                using var doc = JsonDocument.Parse(json);
                var versions = doc.RootElement
                    .GetProperty("versions")
                    .EnumerateArray()
                    .Select(v => v.GetString() ?? "")
                    .Where(v => !string.IsNullOrEmpty(v))
                    .ToList();

                _cache.Set(cacheKey, versions, TimeSpan.FromMinutes(30));
                return versions;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not get versions for {PackageId}", packageId);
                return new();
            }
        }

        // ── EXISTS ────────────────────────────────────────────────────────────

        public async Task<bool> PackageExistsAsync(string packageId, CancellationToken ct = default)
        {
            var versions = await GetPackageVersionsAsync(packageId, ct);
            return versions.Count > 0;
        }
    }
}