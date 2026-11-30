using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;

var builder = WebApplication.CreateBuilder(args);

// ---------- 1. Register services (dependency injection) ----------
builder.Services.AddOpenApi();

// Connect EF Core to PostgreSQL using the "Default" connection string in appsettings.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

// Send/accept enums as text ("Final") instead of numbers in JSON.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

// ---------- 2. Configure the request pipeline ----------
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();               // JSON description of your API at /openapi/v1.json
    app.MapScalarApiReference();    // Interactive test page at /scalar
}

app.UseHttpsRedirection();

// ---------- 3. Endpoints: Companies ----------
var companies = app.MapGroup("/api/companies").WithTags("Companies");

// GET /api/companies  → list all companies
companies.MapGet("/", async (AppDbContext db) =>
    await db.Companies
        .OrderBy(c => c.Ticker)
        .Select(c => new CompanyResponse(c.Id, c.Ticker, c.Name, c.Sector))
        .ToListAsync());

// GET /api/companies/MTNN  → one company
companies.MapGet("/{ticker}", async (string ticker, AppDbContext db) =>
{
    var t = ticker.Trim().ToUpperInvariant();
    var company = await db.Companies
        .Where(c => c.Ticker == t)
        .Select(c => new CompanyResponse(c.Id, c.Ticker, c.Name, c.Sector))
        .FirstOrDefaultAsync();

    return company is null ? Results.NotFound() : Results.Ok(company);
});

// POST /api/companies  → add a company
companies.MapPost("/", async (CreateCompanyRequest req, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(req.Ticker) || string.IsNullOrWhiteSpace(req.Name))
        return Results.BadRequest("Ticker and Name are required.");

    var ticker = req.Ticker.Trim().ToUpperInvariant();

    if (await db.Companies.AnyAsync(c => c.Ticker == ticker))
        return Results.Conflict($"{ticker} already exists.");

    var company = new Company
    {
        Ticker = ticker,
        Name = req.Name.Trim(),
        Sector = req.Sector?.Trim()
    };

    db.Companies.Add(company);
    await db.SaveChangesAsync();   // This is the moment the INSERT runs

    return Results.Created($"/api/companies/{company.Ticker}",
        new CompanyResponse(company.Id, company.Ticker, company.Name, company.Sector));
});

// GET /api/companies/MTNN/dividends  → dividend history for one company
companies.MapGet("/{ticker}/dividends", async (string ticker, AppDbContext db) =>
{
    var t = ticker.Trim().ToUpperInvariant();
    return await db.Dividends
        .Where(d => d.Company.Ticker == t)
        .OrderByDescending(d => d.FinancialYear)
        .Select(d => new DividendResponse(
            d.Id, d.Company.Ticker, d.Company.Name, d.Type, d.Status,
            d.AmountPerShare, d.Currency, d.FinancialYear,
            d.DeclarationDate, d.QualificationDate, d.ClosureDate, d.PaymentDate, d.AgmDate,
            d.Source, d.SourceUrl))
        .ToListAsync();
});

// ---------- 4. Endpoints: Dividends ----------
var dividends = app.MapGroup("/api/dividends").WithTags("Dividends");

// GET /api/dividends/upcoming?days=60  → the dividend calendar
dividends.MapGet("/upcoming", async (int? days, AppDbContext db) =>
{
    var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(1)); // Lagos is UTC+1
    var until = today.AddDays(days ?? 60);

    return await db.Dividends
        .Where(d => d.QualificationDate >= today && d.QualificationDate <= until)
        .OrderBy(d => d.QualificationDate)
        .Select(d => new DividendResponse(
            d.Id, d.Company.Ticker, d.Company.Name, d.Type, d.Status,
            d.AmountPerShare, d.Currency, d.FinancialYear,
            d.DeclarationDate, d.QualificationDate, d.ClosureDate, d.PaymentDate, d.AgmDate,
            d.Source, d.SourceUrl))
        .ToListAsync();
});

// POST /api/dividends  → add a dividend by hand (until the sync service exists)
dividends.MapPost("/", async (CreateDividendRequest req, AppDbContext db) =>
{
    var ticker = req.Ticker.Trim().ToUpperInvariant();
    var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == ticker);
    if (company is null)
        return Results.NotFound($"Company {ticker} not found. Add it first.");

    if (req.AmountPerShare <= 0)
        return Results.BadRequest("AmountPerShare must be greater than 0.");

    var duplicate = await db.Dividends.AnyAsync(d =>
        d.CompanyId == company.Id && d.FinancialYear == req.FinancialYear && d.Type == req.Type);
    if (duplicate)
        return Results.Conflict($"{ticker} already has a {req.Type} dividend for {req.FinancialYear}.");

    var dividend = new Dividend
    {
        CompanyId = company.Id,
        Type = req.Type,
        Status = req.Status ?? DividendStatus.Proposed,
        AmountPerShare = req.AmountPerShare,
        FinancialYear = req.FinancialYear,
        DeclarationDate = req.DeclarationDate,
        QualificationDate = req.QualificationDate,
        ClosureDate = req.ClosureDate,
        PaymentDate = req.PaymentDate,
        AgmDate = req.AgmDate,
        Source = "Manual",
        SourceUrl = req.SourceUrl
    };

    db.Dividends.Add(dividend);
    await db.SaveChangesAsync();

    return Results.Created($"/api/companies/{ticker}/dividends", new DividendResponse(
        dividend.Id, company.Ticker, company.Name, dividend.Type, dividend.Status,
        dividend.AmountPerShare, dividend.Currency, dividend.FinancialYear,
        dividend.DeclarationDate, dividend.QualificationDate, dividend.ClosureDate,
        dividend.PaymentDate, dividend.AgmDate, dividend.Source, dividend.SourceUrl));
});

app.Run();
