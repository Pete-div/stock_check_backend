using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

public static class CompanyEndpoints
{
    public static void MapCompanyEndpoints(this WebApplication app)
    {
        var companies = app.MapGroup("/api/companies").WithTags("Companies");

        // GET /api/companies  → list all companies
        companies.MapGet("/", async (AppDbContext db) =>
            await db.Companies
                .OrderBy(c => c.Ticker)
                .Select(c => new CompanyResponse(c.Id, c.Ticker, c.Name, c.ShortName, c.Sector))
                .ToListAsync());

        // GET /api/companies/MTNN  → one company
        companies.MapGet("/{ticker}", async (string ticker, AppDbContext db) =>
        {
            var t = NormalizeTicker(ticker);
            var company = await db.Companies
                .Where(c => c.Ticker == t)
                .Select(c => new CompanyResponse(c.Id, c.Ticker, c.Name, c.ShortName, c.Sector))
                .FirstOrDefaultAsync();

            return company is null ? Results.NotFound() : Results.Ok(company);
        });

        // POST /api/companies  → add a company (editors only)
        companies.MapPost("/", async (CreateCompanyRequest req, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Ticker) || string.IsNullOrWhiteSpace(req.Name))
                return Results.BadRequest("Ticker and Name are required.");

            var ticker = NormalizeTicker(req.Ticker);

            if (await db.Companies.AnyAsync(c => c.Ticker == ticker))
                return Results.Conflict($"{ticker} already exists.");

            var company = new Company
            {
                Ticker = ticker,
                Name = req.Name.Trim(),
                ShortName = req.ShortName?.Trim(),
                Sector = req.Sector?.Trim()
            };

            db.Companies.Add(company);
            await db.SaveChangesAsync();   // This is the moment the INSERT runs

            return Results.Created($"/api/companies/{company.Ticker}",
                new CompanyResponse(company.Id, company.Ticker, company.Name, company.ShortName, company.Sector));
        }).RequireAuthorization(EditorPolicy);

        // GET /api/companies/MTNN/dividends  → dividend history for one company
        companies.MapGet("/{ticker}/dividends", async (string ticker, AppDbContext db) =>
        {
            var t = NormalizeTicker(ticker);
            return await db.Dividends
                .Where(d => d.Company.Ticker == t)
                .OrderByDescending(d => d.FinancialYear).ThenByDescending(d => d.QualificationDate)
                .Select(d => new DividendResponse(
                    d.Id, d.Company.Ticker, d.Company.Name, d.Type, d.Status,
                    d.AmountPerShare, d.Currency, d.FinancialYear,
                    d.DeclarationDate, d.QualificationDate, d.ClosureDate, d.PaymentDate, d.AgmDate,
                    d.Source, d.SourceUrl))
                .ToListAsync();
        });

        // GET /api/companies/WEMABANK/filings  → latest filings for one company
        companies.MapGet("/{ticker}/filings", async (string ticker, int? limit, AppQueries q) =>
        {
            var t = NormalizeTicker(ticker);
            return await AppQueries.Project(q.Filings().Where(f => f.Company.Ticker == t), Math.Clamp(limit ?? 20, 1, 100)).ToListAsync();
        });

        // GET /api/companies/WEMABANK/report-card  → the latest published report card
        companies.MapGet("/{ticker}/report-card", async (string ticker, AppDbContext db) =>
        {
            var t = NormalizeTicker(ticker);
            var card = await db.ReportCards.AsNoTracking().Include(r => r.Company)
                .Where(r => r.Company.Ticker == t)
                .OrderByDescending(r => r.PublishedAt)
                .FirstOrDefaultAsync();
            return card is null ? Results.NotFound() : Results.Ok(AppQueries.ToResponse(card));
        });

        // POST /api/companies/WEMABANK/report-cards  → publish a new card (editors only)
        companies.MapPost("/{ticker}/report-cards", async (string ticker, CreateReportCardRequest req,
            AppDbContext db, HttpContext http) =>
        {
            var t = NormalizeTicker(ticker);
            var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == t);
            if (company is null) return Results.NotFound($"Company {t} not found.");

            var card = new ReportCard
            {
                Company = company,
                AsOf = req.AsOf,
                PeriodLabel = req.PeriodLabel?.Trim(),
                Momentum = req.Momentum,
                Quality = req.Quality,
                Valuation = req.Valuation,
                Catalyst = req.Catalyst,
                RedFlags = req.RedFlags,
                Summary = req.Summary?.Trim(),
                Editor = http.User.Identity?.Name
            };
            db.ReportCards.Add(card);
            await db.SaveChangesAsync();
            return Results.Created($"/api/companies/{t}/report-card", AppQueries.ToResponse(card));
        }).RequireAuthorization(EditorPolicy);
    }
}
