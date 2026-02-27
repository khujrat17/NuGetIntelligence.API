using Microsoft.Extensions.Options;
using NuGetIntelligence.API.Models;
using System.Text;
using System.Text.Json;

namespace NuGetIntelligence.API.Services
{
    public interface IOpenAIService
    {
        Task<string> GetPackageRecommendationsAsync(string naturalLanguageQuery, string dotNetVersion, CancellationToken ct = default);
        Task<string> GetPackageSummaryAsync(string packageId, string version, string description, List<string> tags, CancellationToken ct = default);
        Task<string> GetComparisonVerdictAsync(List<string> packageIds, List<string> contexts, CancellationToken ct = default);
        Task<string> GenerateWiringCodeAsync(string packageId, string version, string projectType, string dotNetVersion, Dictionary<string, string>? options = null, CancellationToken ct = default);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // AI PROVIDER SETTINGS
    // ═══════════════════════════════════════════════════════════════════════════

    public class AIProviderSettings
    {
        // Set whichever keys you have — fallback chain is automatic
        public string? GroqApiKey      { get; set; }
        public string? GeminiApiKey    { get; set; }
        public string? AnthropicApiKey { get; set; }
        public string? OpenAIApiKey    { get; set; }

        // Model overrides per provider
        public string GroqModel      { get; set; } = "llama3-70b-8192";
        public string GeminiModel    { get; set; } = "gemini-1.5-flash";
        public string AnthropicModel { get; set; } = "claude-3-haiku-20240307";
        public string OpenAIModel    { get; set; } = "gpt-4o";

        public int    MaxTokens   { get; set; } = 2000;
        public double Temperature { get; set; } = 0.3;

        public string SystemPrompt { get; set; } =
            "You are a senior .NET architect with deep expertise in NuGet packages. " +
            "You give precise, opinionated, production-ready advice.";

        /// <summary>Fallback chain: Groq → Gemini → Anthropic → OpenAI</summary>
        public string GetActiveProvider()
        {
            if (!string.IsNullOrEmpty(GroqApiKey))      return "groq";
            if (!string.IsNullOrEmpty(GeminiApiKey))    return "gemini";
            if (!string.IsNullOrEmpty(AnthropicApiKey)) return "anthropic";
            if (!string.IsNullOrEmpty(OpenAIApiKey))    return "openai";
            return "none";
        }

        public bool HasAnyKey() => GetActiveProvider() != "none";
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // MULTI-PROVIDER AI SERVICE
    // Fallback chain: Groq → Gemini → Anthropic → OpenAI
    // ═══════════════════════════════════════════════════════════════════════════

    public class OpenAIService : IOpenAIService
    {
        private readonly IHttpClientFactory _factory;
        private readonly AIProviderSettings _cfg;
        private readonly ILogger<OpenAIService> _logger;

        private static readonly JsonSerializerOptions _json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public OpenAIService(
            IHttpClientFactory factory,
            IOptions<AIProviderSettings> cfg,
            ILogger<OpenAIService> logger)
        {
            _factory = factory;
            _cfg     = cfg.Value;
            _logger  = logger;
        }

        // ── PUBLIC METHODS ────────────────────────────────────────────────────

        public Task<string> GetPackageRecommendationsAsync(
            string query, string dotNetVersion, CancellationToken ct = default)
        {
            var prompt = string.Join("\n",
                "A .NET developer asked: \"" + query + "\"",
                "Target framework: " + dotNetVersion,
                "",
                "Respond with ONLY a JSON array of up to 5 NuGet package IDs that best solve this need.",
                "Order by recommendation strength. Example: [\"Microsoft.AspNetCore.Authentication.JwtBearer\"]",
                "Only include real, well-known packages. No explanation, just the JSON array."
            );
            return CallWithFallbackAsync(prompt, maxTokens: 200, ct: ct);
        }

        public Task<string> GetPackageSummaryAsync(
            string packageId, string version, string description,
            List<string> tags, CancellationToken ct = default)
        {
            var prompt = string.Join("\n",
                "Provide a concise, opinionated 2-3 sentence expert summary of the NuGet package:",
                "Package: " + packageId + " v" + version,
                "Description: " + description,
                "Tags: " + string.Join(", ", tags),
                "",
                "Cover: what it does, when to use it, any caveats or alternatives.",
                "Be direct and practical. No marketing language."
            );
            return CallWithFallbackAsync(prompt, maxTokens: 300, ct: ct);
        }

        public Task<string> GetComparisonVerdictAsync(
            List<string> packageIds, List<string> contexts, CancellationToken ct = default)
        {
            var lines = packageIds.Zip(contexts, (id, ctx) => "- " + id + ": " + ctx);
            var prompt = string.Join("\n",
                "Compare these NuGet packages and give a clear recommendation:",
                string.Join("\n", lines),
                "",
                "Provide 3-4 sentences: key differences, which is best for common use cases,",
                "and any scenarios where each might be preferred.",
                "Be direct with a clear winner if there is one."
            );
            return CallWithFallbackAsync(prompt, maxTokens: 400, ct: ct);
        }

        public Task<string> GenerateWiringCodeAsync(
            string packageId, string version, string projectType,
            string dotNetVersion, Dictionary<string, string>? options = null,
            CancellationToken ct = default)
        {
            var extraOptions = options?.Count > 0
                ? "\nExtra requirements:\n" + string.Join("\n", options.Select(kv => "- " + kv.Key + ": " + kv.Value))
                : string.Empty;

            // Build the JSON schema example using string concat to avoid raw literal issues
            var schemaExample =
                "{\n" +
                "  \"files\": [\n" +
                "    {\n" +
                "      \"fileName\": \"Program.cs\",\n" +
                "      \"language\": \"csharp\",\n" +
                "      \"purpose\": \"Main registration and configuration\",\n" +
                "      \"content\": \"// full code here...\"\n" +
                "    }\n" +
                "  ],\n" +
                "  \"steps\": [\n" +
                "    \"Step 1: Install the package: dotnet add package " + packageId + "\",\n" +
                "    \"Step 2: ...\"\n" +
                "  ],\n" +
                "  \"notes\": \"Any important notes, gotchas, or best practices.\"\n" +
                "}";

            var prompt = string.Join("\n",
                "Generate complete, production-ready wiring/setup code for:",
                "Package: " + packageId + " v" + version,
                "Project type: " + projectType,
                ".NET version: " + dotNetVersion + extraOptions,
                "",
                "Return ONLY valid JSON in this exact structure (no markdown, no extra text):",
                schemaExample,
                "",
                "Include:",
                "- NuGet install command as step 1",
                "- Full working code for Program.cs (service registration, middleware)",
                "- appsettings.json snippet if config is needed",
                "- A real usage example class/controller",
                "- Proper error handling and comments",
                "Only output the JSON object above, nothing else."
            );

            return CallWithFallbackAsync(prompt, maxTokens: _cfg.MaxTokens, ct: ct);
        }

        // ════════════════════════════════════════════════════════════════════════
        // FALLBACK CHAIN: Groq → Gemini → Anthropic → OpenAI
        // ════════════════════════════════════════════════════════════════════════

        private async Task<string> CallWithFallbackAsync(
            string userPrompt, int maxTokens, CancellationToken ct)
        {
            if (!_cfg.HasAnyKey())
            {
                _logger.LogWarning("No AI API keys configured.");
                return "[AI features require at least one API key: Groq, Gemini, Anthropic, or OpenAI]";
            }

            // Ordered fallback chain — only entries with a key are tried
            var chain = new List<(string Name, bool HasKey, Func<string, int, CancellationToken, Task<string>> Call)>
            {
                ("Groq",      !string.IsNullOrEmpty(_cfg.GroqApiKey),      CallGroqAsync),
                ("Gemini",    !string.IsNullOrEmpty(_cfg.GeminiApiKey),    CallGeminiAsync),
                ("Anthropic", !string.IsNullOrEmpty(_cfg.AnthropicApiKey), CallAnthropicAsync),
                ("OpenAI",    !string.IsNullOrEmpty(_cfg.OpenAIApiKey),    CallOpenAIAsync),
            };

            var errors = new List<string>();

            foreach (var (name, hasKey, call) in chain)
            {
                if (!hasKey) continue;

                try
                {
                    _logger.LogInformation("[AI] Trying provider: {Provider}", name);
                    var result = await call(userPrompt, maxTokens, ct);

                    if (!string.IsNullOrWhiteSpace(result) && !result.StartsWith("[AI"))
                    {
                        _logger.LogInformation("[AI] Provider {Provider} succeeded.", name);
                        return result;
                    }

                    errors.Add(name + ": returned empty");
                }
                catch (TaskCanceledException)
                {
                    _logger.LogWarning("[AI] Provider {Provider} timed out. Falling back...", name);
                    errors.Add(name + ": timeout");
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[AI] Provider {Provider} failed. Falling back...", name);
                    errors.Add(name + ": " + ex.Message);
                }
            }

            var errorSummary = string.Join(" | ", errors);
            _logger.LogError("[AI] All providers failed: {Errors}", errorSummary);
            return "[All AI providers failed: " + errorSummary + "]";
        }

        // ════════════════════════════════════════════════════════════════════════
        // PROVIDER IMPLEMENTATIONS
        // ════════════════════════════════════════════════════════════════════════

        // ── GROQ (OpenAI-compatible) ──────────────────────────────────────────

        private async Task<string> CallGroqAsync(string prompt, int maxTokens, CancellationToken ct)
        {
            var client = _factory.CreateClient();
            client.BaseAddress = new Uri("https://api.groq.com/openai/");
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _cfg.GroqApiKey);
            client.Timeout = TimeSpan.FromSeconds(30);

            var payload = new
            {
                model       = _cfg.GroqModel,
                temperature = _cfg.Temperature,
                max_tokens  = Math.Min(maxTokens, 8000), // Groq free tier cap
                messages    = new[]
                {
                    new { role = "system", content = _cfg.SystemPrompt },
                    new { role = "user",   content = prompt }
                }
            };

            return await CallOpenAICompatibleEndpointAsync(client, "v1/chat/completions", payload, ct);
        }

        // ── GEMINI ────────────────────────────────────────────────────────────

        private async Task<string> CallGeminiAsync(string prompt, int maxTokens, CancellationToken ct)
        {
            var client = _factory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(45);

            var url = "https://generativelanguage.googleapis.com/v1beta/models/"
                    + _cfg.GeminiModel
                    + ":generateContent?key=" + _cfg.GeminiApiKey;

            var payload = new
            {
                system_instruction = new
                {
                    parts = new[] { new { text = _cfg.SystemPrompt } }
                },
                contents = new[]
                {
                    new
                    {
                        parts = new[] { new { text = prompt } }
                    }
                },
                generationConfig = new
                {
                    temperature     = _cfg.Temperature,
                    maxOutputTokens = maxTokens
                }
            };

            var body = new StringContent(
                JsonSerializer.Serialize(payload, _json), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync(url, body, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException("Gemini " + (int)resp.StatusCode + ": " + err);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString() ?? string.Empty;
        }

        // ── ANTHROPIC ─────────────────────────────────────────────────────────

        private async Task<string> CallAnthropicAsync(string prompt, int maxTokens, CancellationToken ct)
        {
            var client = _factory.CreateClient();
            client.BaseAddress = new Uri("https://api.anthropic.com/");
            client.DefaultRequestHeaders.Add("x-api-key", _cfg.AnthropicApiKey);
            client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
            client.Timeout = TimeSpan.FromSeconds(60);

            var payload = new
            {
                model      = _cfg.AnthropicModel,
                max_tokens = maxTokens,
                system     = _cfg.SystemPrompt,
                messages   = new[]
                {
                    new { role = "user", content = prompt }
                }
            };

            var body = new StringContent(
                JsonSerializer.Serialize(payload, _json), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync("v1/messages", body, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException("Anthropic " + (int)resp.StatusCode + ": " + err);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement
                .GetProperty("content")[0]
                .GetProperty("text")
                .GetString() ?? string.Empty;
        }

        // ── OPENAI ────────────────────────────────────────────────────────────

        private async Task<string> CallOpenAIAsync(string prompt, int maxTokens, CancellationToken ct)
        {
            var client = _factory.CreateClient();
            client.BaseAddress = new Uri("https://api.openai.com/");
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _cfg.OpenAIApiKey);
            client.Timeout = TimeSpan.FromSeconds(60);

            var payload = new
            {
                model       = _cfg.OpenAIModel,
                temperature = _cfg.Temperature,
                max_tokens  = maxTokens,
                messages    = new[]
                {
                    new { role = "system", content = _cfg.SystemPrompt },
                    new { role = "user",   content = prompt }
                }
            };

            return await CallOpenAICompatibleEndpointAsync(client, "v1/chat/completions", payload, ct);
        }

        // ── SHARED: OpenAI-Compatible Response Parser ─────────────────────────

        private static async Task<string> CallOpenAICompatibleEndpointAsync(
            HttpClient client, string endpoint, object payload, CancellationToken ct)
        {
            var jsonOpts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            var body = new StringContent(
                JsonSerializer.Serialize(payload, jsonOpts), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync(endpoint, body, ct);

            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException("API " + (int)resp.StatusCode + ": " + err);
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);

            return doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? string.Empty;
        }
    }
}
