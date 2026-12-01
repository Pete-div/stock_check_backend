using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using stockCheck.Data;
using stockCheck.Endpoints;
using stockCheck.Models;
using stockCheck.Services;

var builder = WebApplication.CreateBuilder(args);

// ---------- 1. Register services (dependency injection) ----------

// OpenAPI document at /openapi/v1.json, with a "Bearer" scheme so Swagger UI shows an Authorize button.
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, ct) =>
    {
        document.Info.Title = "stockCheck API";
        document.Info.Description = "NGX stock report cards, dividend calendar, filings and watchlists. " +
            "Sign in with POST /api/auth/login, then click Authorize and paste the accessToken.";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            In = ParameterLocation.Header,
            Description = "Paste the accessToken from /api/auth/login (without the word Bearer)."
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = []
        });
        return Task.CompletedTask;
    });
});

// Connect EF Core to PostgreSQL using the "Default" connection string in appsettings.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// Authentication: ASP.NET Core Identity's built-in API endpoints (register, login, refresh…)
// issue bearer tokens; users are stored in our PostgreSQL database.
builder.Services.AddIdentityApiEndpoints<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
    })
    .AddEntityFrameworkStores<AppDbContext>();

// Editors (who can add companies, dividends, filings, report cards) are listed by email in
// appsettings "Auth:EditorEmails". NOTE: turn on email confirmation before production,
// otherwise anyone could register an editor's email address first.
var editorEmails = builder.Configuration.GetSection("Auth:EditorEmails").Get<string[]>() ?? [];
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(EndpointHelpers.EditorPolicy, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(ctx =>
        {
            var email = ctx.User.FindFirstValue(ClaimTypes.Email) ?? ctx.User.Identity?.Name;
            return email is not null && editorEmails.Contains(email, StringComparer.OrdinalIgnoreCase);
        }));

// Send/accept enums as text ("Final") instead of numbers in JSON.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// App services.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<NgxCalendar>();
builder.Services.AddScoped<AppQueries>();
builder.Services.AddScoped<DividendSyncService>();
builder.Services.AddHostedService<DividendSyncWorker>();

// Kobo Terminal API client. Key comes from config: dotnet user-secrets set "KoboTerminal:ApiKey" "<key>"
builder.Services.AddHttpClient<KoboTerminalClient>(http =>
{
    http.BaseAddress = new Uri(builder.Configuration["KoboTerminal:BaseUrl"] ?? "https://koboterminal.com/");
    http.DefaultRequestHeaders.Add("X-API-Key", builder.Configuration["KoboTerminal:ApiKey"] ?? "");
    http.Timeout = TimeSpan.FromSeconds(30);
});

// Let the web/PWA frontend call the API from another origin during development.
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:3000"])
          .AllowAnyHeader()
          .AllowAnyMethod()));

var app = builder.Build();

// ---------- 2. Configure the request pipeline ----------
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();               // JSON description of your API at /openapi/v1.json
    app.MapScalarApiReference();    // Interactive test page at /scalar
    app.UseSwaggerUI(options =>     // Swagger UI at /swagger
    {
        options.SwaggerEndpoint("/openapi/v1.json", "stockCheck API v1");
        options.EnablePersistAuthorization(); // Keep the bearer token across page reloads
    });

    // Apply migrations and load the sample data from the mock-ups into an empty database.
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    if (app.Configuration.GetValue("SeedSampleData", true))
        await DevSeeder.SeedAsync(db, scope.ServiceProvider.GetRequiredService<NgxCalendar>());
}

app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

// ---------- 3. Endpoints ----------
// POST /api/auth/register, /api/auth/login, /api/auth/refresh, GET /api/auth/manage/info …
app.MapGroup("/api/auth").WithTags("Auth").MapIdentityApi<AppUser>();

app.MapHomeEndpoints();       // /api/home, /api/market/status
app.MapFilingEndpoints();     // /api/filings
app.MapDividendEndpoints();   // /api/dividends
app.MapCalendarEndpoints();   // /api/calendar
app.MapCompanyEndpoints();    // /api/companies
app.MapMeEndpoints();         // /api/me, /api/me/watchlist
app.MapAdminEndpoints();      // /api/admin (editors)

app.Run();
