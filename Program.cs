using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi.Models;
using NuGetIntelligence.API;
using NuGetIntelligence.API.Middleware;
using NuGetIntelligence.API.Models;
using NuGetIntelligence.API.Services;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// ──────────────────────────────────────────────
// 1. CONTROLLERS & JSON
// ──────────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(opt =>
    {
        opt.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        opt.JsonSerializerOptions.WriteIndented = true;
    });

// ──────────────────────────────────────────────
// 2. HTTP CLIENTS
// ──────────────────────────────────────────────

// Typed client: AddHttpClient<TInterface, TImpl> registers BOTH the configured
// HttpClient AND the interface→implementation mapping in DI automatically.
// Do NOT add a separate AddScoped<INuGetApiService, NuGetApiService> — it
// overwrites this and the NuGetApiService constructor gets a bare HttpClient
// with no BaseAddress, causing InvalidOperationException at runtime.
builder.Services.AddHttpClient<INuGetApiService, NuGetApiService>(client =>
{
    client.BaseAddress = new Uri("https://api.nuget.org/");
    client.DefaultRequestHeaders.Add("User-Agent", "NuGetIntelligence/1.0");
    client.Timeout = TimeSpan.FromSeconds(20);
});

// IHttpClientFactory is registered automatically by AddHttpClient above.
// OpenAIService injects IHttpClientFactory and creates per-provider clients
// with full absolute URLs, so no named clients or BaseAddress needed here.

// ──────────────────────────────────────────────
// 3. SERVICES (DI)
// ──────────────────────────────────────────────
builder.Services.AddSingleton<ICacheService, MemoryCacheService>();
// INuGetApiService is already registered by AddHttpClient<INuGetApiService, NuGetApiService> above.
builder.Services.AddScoped<IOpenAIService, OpenAIService>();
builder.Services.AddScoped<IPackageAnalyzerService, PackageAnalyzerService>();
builder.Services.AddScoped<ICompatibilityService, CompatibilityService>();
builder.Services.AddScoped<ICodeGeneratorService, CodeGeneratorService>();
builder.Services.AddScoped<IPackageIntelligenceService, PackageIntelligenceService>();
builder.Services.AddMemoryCache();

// ──────────────────────────────────────────────
// 4. CORS
// ──────────────────────────────────────────────
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
        policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// ──────────────────────────────────────────────
// 5. RATE LIMITING
// ──────────────────────────────────────────────
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("api", limiterOptions =>
    {
        limiterOptions.PermitLimit = 60;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiterOptions.QueueLimit = 10;
    });
    options.RejectionStatusCode = 429;
});

// ──────────────────────────────────────────────
// 6. SWAGGER / OPENAPI
// ──────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "NuGet Package Intelligence API",
        Version = "v1",
        Description = "AI-powered NuGet package recommendations, compatibility analysis, and wiring code generation.",
        Contact = new OpenApiContact { Name = "Dev Team", Email = "dev@yourdomain.com" }
    });
    c.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = "X-API-Key",
        Description = "API Key for authentication"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "ApiKey" }
            },
            Array.Empty<string>()
        }
    });
    // Include XML docs if available
    var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath)) c.IncludeXmlComments(xmlPath);
});

// ──────────────────────────────────────────────
// 7. HEALTH CHECKS
// ──────────────────────────────────────────────
builder.Services.AddHealthChecks()
    .AddCheck<NuGetApiHealthCheck>("nuget_api")
    .AddCheck<AIProviderHealthCheck>("ai_provider");

// ──────────────────────────────────────────────
// 8. OPTIONS / CONFIG
// ──────────────────────────────────────────────
builder.Services.Configure<AppSettings>(builder.Configuration.GetSection("AppSettings"));
builder.Services.Configure<AIProviderSettings>(builder.Configuration.GetSection("AI"));

var app = builder.Build();

// ──────────────────────────────────────────────
// 9. MIDDLEWARE PIPELINE
// ──────────────────────────────────────────────
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "NuGet Intelligence v1");
        c.RoutePrefix = "swagger";
        c.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.List);
    });
}

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseMiddleware<ApiKeyMiddleware>();
app.UseHttpsRedirection();
app.UseCors("AllowAll");
app.UseRateLimiter();
app.UseRouting();
app.MapControllers();
app.MapHealthChecks("/health");

// Redirect root to swagger in dev
if (app.Environment.IsDevelopment())
    app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();