using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Petel.Core.Abstractions;
using Petel.Core.Security;
using Petel.Core.Session;
using PetelAssistants.Api.Configuration;
using PetelAssistants.Api.Data;
using PetelAssistants.Api.Services;
using PetelAssistants.Api.Services.Ai;
using PetelAssistants.Api.Tenancy;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();

// ── CORS ───────────────────────────────────────────────────────────────────
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:5239", "https://localhost:7239" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowBlazorClient", policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials());
});

// ── Configuration ──────────────────────────────────────────────────────────
builder.Services.Configure<DatabaseSettings>(
    builder.Configuration.GetSection("Database"));
builder.Services.Configure<SharedDatabaseSettings>(
    builder.Configuration.GetSection("SharedDatabase"));
builder.Services.Configure<SecuritySettings>(
    builder.Configuration.GetSection("Security"));
builder.Services.Configure<MeitarApiSettings>(
    builder.Configuration.GetSection("MeitarApi"));
builder.Services.Configure<AiSettings>(
    builder.Configuration.GetSection("AiSettings"));

// ── Tenant context (scoped per request) ───────────────────────────────────
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();

// ── Data encryption (required before AssistDbContext) ─────────────────────
builder.Services.AddSingleton<DataEncryptionService>();

// ── Shared Npgsql data source (one pool for AssistDbContext + SharedDbContext) ──
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
// Cap pool unless the connection string already sets Maximum/Max Pool Size (avoids
// exhausting local Postgres when ATH, tools, and multiple API instances also connect).
if (!ConnectionStringSpecifiesMaxPoolSize(connectionString))
    dataSourceBuilder.ConnectionStringBuilder.MaxPoolSize = 20;
var dataSource = dataSourceBuilder.Build();
builder.Services.AddSingleton(dataSource);

// ── assist_schema DbContext (tenant-scoped, global query filters active) ──
builder.Services.AddDbContext<AssistDbContext>((serviceProvider, options) =>
{
    var dbSettings = serviceProvider.GetRequiredService<IOptions<DatabaseSettings>>().Value;
    var npgsqlDataSource = serviceProvider.GetRequiredService<NpgsqlDataSource>();
    options.UseNpgsql(
        npgsqlDataSource,
        npgsqlOptions => npgsqlOptions.MigrationsHistoryTable(
            "__EFMigrationsHistory",
            dbSettings.SchemaName
        )
    );
});

// ── shared_schema DbContext (global reference data, no tenant filter) ─────
builder.Services.AddDbContext<SharedDbContext>((serviceProvider, options) =>
{
    var npgsqlDataSource = serviceProvider.GetRequiredService<NpgsqlDataSource>();
    options.UseNpgsql(npgsqlDataSource);
});

// ── Session / auth services ────────────────────────────────────────────────
builder.Services.AddSingleton<SystemAttributeCache>();
builder.Services.AddSingleton<IAttributeCache>(sp => sp.GetRequiredService<SystemAttributeCache>());
builder.Services.AddSingleton<UserSessionService>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddHostedService<SystemAttributeLoaderHostedService>();

// ── Action authorization service ───────────────────────────────────────────
builder.Services.AddSingleton<ActionAuthorizationService>();

// ── Domain services ────────────────────────────────────────────────────────
builder.Services.AddScoped<PersonService>();
builder.Services.AddScoped<PersonsFileProcessor>();
builder.Services.AddScoped<SalaryFileProcessor>();
builder.Services.AddScoped<SalaryAutoAllocationService>();
builder.Services.AddScoped<EntitlementFileProcessor>();
builder.Services.AddScoped<ClassAssistantEntitlementFileProcessor>();
builder.Services.AddScoped<PersonalEntitlementFileProcessor>();
builder.Services.AddScoped<ApprovalTypeWordingResolver>();
builder.Services.AddScoped<PersonalApprovalsPdfParser>();

builder.Services.AddScoped<OrgUnitService>();
builder.Services.AddScoped<InstitutionRosterFileProcessor>();
builder.Services.AddScoped<EntitlementService>();
builder.Services.AddScoped<YearlyBudgetService>();
builder.Services.AddScoped<GregorianYearService>();
builder.Services.AddScoped<FullPositionHoursResolver>();
builder.Services.AddScoped<MonthlyImportComparisonService>();
builder.Services.AddScoped<LocalityComparisonSplitService>();

// ── AI chat (provider-agnostic) ────────────────────────────────────────────
builder.Services.AddSingleton<AiChatClientFactory>();
builder.Services.AddScoped<AiDomainQueryService>();
builder.Services.AddScoped<AiChatService>();

// ── Meitar data API client ─────────────────────────────────────────────────
// BaseAddress must end with '/' so relative paths like "data/query" resolve under /api/
// (without it, HttpClient replaces the last segment → http://host/data/query → 405).
var meitarSettings = builder.Configuration.GetSection("MeitarApi").Get<MeitarApiSettings>();
var meitarBaseUrl = (meitarSettings?.BaseUrl ?? "http://localhost:5105/api").TrimEnd('/') + "/";
builder.Services.AddHttpClient("MeitarApi", client =>
{
    client.BaseAddress = new Uri(meitarBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(meitarSettings?.TimeoutSeconds ?? 60);
});
builder.Services.AddScoped<IMeitarDataService, MeitarDataService>();
builder.Services.AddScoped<MeitarMucarimEntitlementMatchService>();
builder.Services.AddScoped<MeitarEntitlementShareMatchService>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var jwtService = scope.ServiceProvider.GetRequiredService<JwtTokenService>();
    var sessionService = scope.ServiceProvider.GetRequiredService<UserSessionService>();
    sessionService.SetJwtTokenService(jwtService);
}

// ── Initialize action authorization cache ─────────────────────────────────
try
{
    var actionAuthService = app.Services.GetRequiredService<ActionAuthorizationService>();
    await actionAuthService.InitializeAsync();
}
catch (Exception ex)
{
    var startupLogger = app.Services.GetRequiredService<ILogger<Program>>();
    startupLogger.LogWarning(ex, "ActionAuthorizationService initialization failed — tables may not exist yet");
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseCors("AllowBlazorClient");

app.MapControllers();

app.Run();

static bool ConnectionStringSpecifiesMaxPoolSize(string connectionString) =>
    connectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase)
    || connectionString.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase);
