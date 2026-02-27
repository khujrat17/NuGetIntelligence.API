using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using NuGetIntelligence.API.Services;

namespace NuGetIntelligence.API
{
    public class NuGetApiHealthCheck : IHealthCheck
    {
        private readonly IHttpClientFactory _factory;

        public NuGetApiHealthCheck(IHttpClientFactory factory) => _factory = factory;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken ct = default)
        {
            try
            {
                var client = _factory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(5);
                var resp = await client.GetAsync("https://api.nuget.org/v3/index.json", ct);
                return resp.IsSuccessStatusCode
                    ? HealthCheckResult.Healthy("NuGet API is reachable.")
                    : HealthCheckResult.Degraded("NuGet API returned " + resp.StatusCode);
            }
            catch (Exception ex)
            {
                return HealthCheckResult.Unhealthy("NuGet API unreachable.", ex);
            }
        }
    }

    public class AIProviderHealthCheck : IHealthCheck
    {
        private readonly AIProviderSettings _cfg;

        public AIProviderHealthCheck(IOptions<AIProviderSettings> cfg)
        {
            _cfg = cfg.Value;
        }

        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken ct = default)
        {
            var provider = _cfg.GetActiveProvider();

            if (provider == "none")
            {
                return Task.FromResult(HealthCheckResult.Degraded(
                    "No AI provider keys configured. Set Groq, Gemini, Anthropic, or OpenAI key in appsettings.json [AI] section."));
            }

            var configured = new List<string>();
            if (!string.IsNullOrEmpty(_cfg.GroqApiKey))      configured.Add("Groq");
            if (!string.IsNullOrEmpty(_cfg.GeminiApiKey))    configured.Add("Gemini");
            if (!string.IsNullOrEmpty(_cfg.AnthropicApiKey)) configured.Add("Anthropic");
            if (!string.IsNullOrEmpty(_cfg.OpenAIApiKey))    configured.Add("OpenAI");

            return Task.FromResult(HealthCheckResult.Healthy(
                "AI providers configured: " + string.Join(", ", configured) +
                " | Active: " + provider));
        }
    }
}
