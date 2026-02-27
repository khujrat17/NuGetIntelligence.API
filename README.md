# NuGet Package Intelligence — Complete Guide
### AI-powered package advisor for .NET developers

---

## What It Does

Paste a package name OR describe your need in plain English:
- **"I need JWT auth with refresh tokens"** → AI resolves to best packages, shows health/compatibility, generates full wiring code
- **"Serilog"** → Direct NuGet search with deep analysis, health score, compat check
- Compare multiple packages side-by-side with an AI verdict
- Generate production-ready boilerplate for any package in any project type

AI features work with **any combination** of Groq, Gemini, Anthropic, or OpenAI — the system automatically falls back through providers if one fails or isn't configured.

---

## Architecture

```
┌─────────────────────────────────────────────────┐
│              Frontend (index.html)               │
│    Search · Compare · Code Generator            │
└────────────────────┬────────────────────────────┘
                     │ REST (JSON)
┌────────────────────▼────────────────────────────┐
│           .NET 8 Web API                         │
│  PackagesController                              │
│    ├── POST /api/v1/packages/search              │
│    ├── GET  /api/v1/packages/{id}/analyze        │
│    ├── POST /api/v1/packages/compare             │
│    └── POST /api/v1/packages/generate-code       │
│                                                  │
│  Services Layer                                  │
│    ├── PackageIntelligenceService (orchestrator) │
│    ├── NuGetApiService            (api.nuget.org)│
│    ├── OpenAIService              (multi-AI)     │
│    │     ├── Groq    (primary)                   │
│    │     ├── Gemini  (fallback 1)                │
│    │     ├── Anthropic (fallback 2)              │
│    │     └── OpenAI  (fallback 3)                │
│    ├── PackageAnalyzerService     (health score) │
│    ├── CompatibilityService       (TFM analysis) │
│    └── CodeGeneratorService       (AI codegen)   │
│                                                  │
│  Infrastructure                                  │
│    ├── ApiKeyMiddleware           (auth)          │
│    ├── ExceptionHandlingMiddleware(global errors) │
│    ├── MemoryCacheService         (in-memory)     │
│    ├── RateLimiter                (60 req/min)    │
│    └── Health Checks              (/health)       │
└──────┬──────────┬──────────┬───────────┬─────────┘
       │          │          │           │
  ┌────▼───┐ ┌───▼────┐ ┌───▼────┐ ┌───▼────┐
  │ NuGet  │ │  Groq  │ │Gemini  │ │Anthropic│
  │  API   │ │  API   │ │  API   │ │  /OAI  │
  └────────┘ └────────┘ └────────┘ └────────┘
```

---

## AI Provider Fallback Chain

The system tries providers in this order and automatically moves to the next if one fails, times out, or returns an empty response:

```
1. Groq       → llama3-70b-8192          (fastest, cheapest, try first)
2. Gemini     → gemini-1.5-flash         (generous free tier)
3. Anthropic  → claude-3-haiku-20240307  (high quality fallback)
4. OpenAI     → gpt-4o                   (last resort)
```

**You only need ONE key to get AI features.** Configure whichever provider you have access to — the rest are skipped automatically.

---

## Project Structure

```
NuGetIntelligence/
├── API/
│   ├── Program.cs                          ← App entry + DI + middleware pipeline
│   ├── NuGetIntelligence.API.csproj        ← .NET 8 project file
│   ├── appsettings.json                    ← Config (API keys, AI providers, settings)
│   ├── HealthChecks.cs                     ← NuGet + AI provider health checks
│   ├── Controllers/
│   │   └── PackagesController.cs           ← All REST endpoints
│   ├── DTOs/
│   │   └── Models.cs                       ← Request/Response DTOs + models
│   ├── Services/
│   │   ├── NuGetApiService.cs              ← api.nuget.org client
│   │   ├── OpenAIService.cs                ← Multi-AI fallback service
│   │   ├── PackageIntelligenceService.cs   ← Main orchestrator
│   │   └── SupportingServices.cs           ← Cache, Analyzer, Compat, CodeGen
│   └── Middleware/
│       └── Middleware.cs                   ← API key auth + exception handler
└── frontend/
    └── index.html                          ← Self-contained UI (zero dependencies)
```

---

## Step-by-Step Setup

### STEP 1 — Prerequisites

```bash
# Requires .NET 8 SDK
dotnet --version  # must be 8.x.x
# https://dotnet.microsoft.com/download/dotnet/8.0
```

### STEP 2 — Create the Project

```bash
dotnet new webapi -n NuGetIntelligence.API --no-openapi
cd NuGetIntelligence.API

# Remove boilerplate
rm -f Controllers/WeatherForecastController.cs WeatherForecast.cs

# Only one external package needed
dotnet add package Swashbuckle.AspNetCore --version 6.5.0
```

### STEP 3 — Copy the Source Files

Paste the provided source files into these locations:
```
Program.cs                              → replace generated
appsettings.json                        → replace generated
Controllers/PackagesController.cs       → new
DTOs/Models.cs                          → new (mkdir DTOs)
Services/NuGetApiService.cs             → new (mkdir Services)
Services/OpenAIService.cs               → new
Services/PackageIntelligenceService.cs  → new
Services/SupportingServices.cs          → new
Middleware/Middleware.cs                → new (mkdir Middleware)
HealthChecks.cs                         → new
```

### STEP 4 — Configure AI Providers

Edit `appsettings.json`. Fill in **at least one** AI provider key — the rest can be left empty:

```json
{
  "AppSettings": {
    "ApiKeys": [ "your-secret-api-key" ],
    "CacheDurationMinutes": 60,
    "EnableAIRecommendations": true
  },
  "AI": {
    "GroqApiKey":      "gsk_...",
    "GeminiApiKey":    "",
    "AnthropicApiKey": "",
    "OpenAIApiKey":    "",

    "GroqModel":      "llama3-70b-8192",
    "GeminiModel":    "gemini-1.5-flash",
    "AnthropicModel": "claude-3-haiku-20240307",
    "OpenAIModel":    "gpt-4o",

    "MaxTokens":   2000,
    "Temperature": 0.3
  }
}
```

#### Where to get free API keys

| Provider | Free Tier | Sign-up URL |
|---|---|---|
| **Groq** | Generous free tier, very fast | https://console.groq.com |
| **Gemini** | Free tier available | https://aistudio.google.com |
| **Anthropic** | Paid only | https://console.anthropic.com |
| **OpenAI** | Paid only | https://platform.openai.com |

> **No AI key at all?** The API still fully works for direct package search, health scoring, compatibility checking, and comparison. Only natural language resolution and code generation require an AI provider.

### STEP 5 — Run

```bash
dotnet build
dotnet run

# Endpoints:
#   Swagger:  http://localhost:5000/swagger
#   Health:   http://localhost:5000/health  ← shows which AI providers are active
#   API:      http://localhost:5000/api/v1/packages/...
```

Check `/health` to confirm which AI providers are detected:
```json
{
  "ai_provider": {
    "status": "Healthy",
    "description": "AI providers configured: Groq, Anthropic | Active: groq"
  }
}
```

### STEP 6 — Frontend

Open `frontend/index.html` in a browser. Update at the top of the script:
```javascript
const API_BASE = 'http://localhost:5000/api/v1';
const API_KEY  = 'your-secret-api-key';
```

---

## API Reference

### POST /api/v1/packages/search
```json
{
  "query": "I need JWT auth with refresh tokens",
  "dotNetVersion": "net8.0",
  "maxResults": 5,
  "includePrerelease": false,
  "generateWiringCode": true,
  "projectType": "webapi"
}
```

### GET /api/v1/packages/{id}/analyze?dotNetVersion=net8.0

### POST /api/v1/packages/compare
```json
{ "packageIds": ["Serilog","NLog","Microsoft.Extensions.Logging.Console"], "dotNetVersion": "net8.0" }
```

### POST /api/v1/packages/generate-code
```json
{
  "packageId": "Microsoft.AspNetCore.Authentication.JwtBearer",
  "packageVersion": "8.0.0",
  "projectType": "webapi",
  "dotNetVersion": "net8.0"
}
```

---

## Production Checklist

### Security
- [ ] Move all secrets to environment variables or Azure Key Vault — never commit keys to source control
- [ ] Restrict CORS to your actual frontend origin
- [ ] Enable HTTPS redirect
- [ ] Tune rate limiting for your traffic

### Environment Variables (recommended for all providers)
```bash
# App auth key
export AppSettings__ApiKeys__0="your-production-key"

# AI providers — set whichever you have
export AI__GroqApiKey="gsk_..."
export AI__GeminiApiKey="AIza..."
export AI__AnthropicApiKey="sk-ant-..."
export AI__OpenAIApiKey="sk-..."
```

### Docker
```dockerfile
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["NuGetIntelligence.API.csproj", "."]
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "NuGetIntelligence.API.dll"]
```

```bash
docker build -t nuget-intelligence .
docker run -p 8080:8080 \
  -e AppSettings__ApiKeys__0="your-key" \
  -e AI__GroqApiKey="gsk_..." \
  -e AI__AnthropicApiKey="sk-ant-..." \
  nuget-intelligence
```

### Scale to Multi-Instance
Swap `IMemoryCache` → Redis so cache is shared across instances:
```bash
dotnet add package Microsoft.Extensions.Caching.StackExchangeRedis
```
```csharp
builder.Services.AddStackExchangeRedisCache(options =>
    options.Configuration = builder.Configuration["Redis:ConnectionString"]);
```

---

## Customising the AI Fallback Chain

The fallback order is defined in `OpenAIService.cs` inside `CallWithFallbackAsync`. To change priority, reorder the list:

```csharp
var chain = new List<(string Name, bool HasKey, Func<...> Call)>
{
    ("Groq",      !string.IsNullOrEmpty(_cfg.GroqApiKey),      CallGroqAsync),
    ("Gemini",    !string.IsNullOrEmpty(_cfg.GeminiApiKey),    CallGeminiAsync),
    ("Anthropic", !string.IsNullOrEmpty(_cfg.AnthropicApiKey), CallAnthropicAsync),
    ("OpenAI",    !string.IsNullOrEmpty(_cfg.OpenAIApiKey),    CallOpenAIAsync),
};
```

To use Anthropic first and Groq as fallback, simply move the Anthropic entry to the top.

To override the model used per provider, update the `AI` section in `appsettings.json`:
```json
"AI": {
  "GroqModel":      "mixtral-8x7b-32768",
  "AnthropicModel": "claude-3-5-sonnet-20241022"
}
```

---

## Troubleshooting

| Issue | Fix |
|---|---|
| 401 Unauthorized | Add `X-API-Key` header, or set `ApiKeys` to `[]` for dev mode |
| AI returns `[All AI providers failed: ...]` | Check your keys in `appsettings.json`; verify in `/health` which are detected |
| AI returns placeholder text | No AI keys configured — add at least one provider key |
| Package not found (404) | Package IDs are case-sensitive; verify exact spelling on nuget.org |
| Slow first response | Normal — first call hits NuGet API; subsequent calls are cached (60 min TTL) |
| CORS errors in browser | Add your frontend URL to the CORS policy in `Program.cs` |
| One AI provider always fails | It will auto-skip to the next — check logs for `[AI] Provider X failed` messages |