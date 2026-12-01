using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

// The "Dividends" screen (tabs: All / Open / To be paid / Paid).
public static class DividendEndpoints
{
    public static void MapDividendEndpoints(this WebApplication app)
    {
        var dividends = app.MapGroup("/api/dividends").WithTags("Dividends");

        // GET /api/dividends                 → every dividend
        // GET /api/dividends?year=2026&view=paid&ticker=ZENITHBANK&watchlistOnly=true
        dividends.MapGet("/", async (string? view, string? ticker, bool? watchlistOnly, int? year,
            DateOnly? from, DateOnly? to, ClaimsPrincipal user, AppQueries q, CancellationToken ct) =>
        {
            string? userId = null;
            if (watchlistOnly == true)
            {
                userId = user.UserId();
                if (userId is null) return Results.Unauthorized();
            }
            return Results.Ok(await q.GetDividendCalendarAsync(view, ticker, userId, ct, year, from, to));
        })
        .WithSummary("All dividends (interim, final, special) with last day to buy (T+1). view = all | open | to-be-paid | paid; optional year, from, to (qualification date), ticker.");

        // GET /api/dividends/upcoming?days=60  → every dividend with a qualification date in the next N days
        dividends.MapGet("/upcoming", async (int? days, NgxCalendar cal, AppDbContext db, AppQueries q) =>
        {
            var today = cal.Today;
            var until = today.AddDays(Math.Clamp(days ?? 60, 1, 365));

            var rows = await db.Dividends.AsNoTracking().Include(d => d.Company)
                .Where(d => d.Status != DividendStatus.Cancelled)
                .Where(d => d.QualificationDate >= today && d.QualificationDate <= until)
                .OrderBy(d => d.QualificationDate)
                .ToListAsync();
            return rows.Select(q.ToCalendarItem).ToList();
        })
        .WithSummary("Dividends whose qualification date falls in the next N days (default 60).");

        // POST /api/dividends  → add a dividend by hand (editors only)
        dividends.MapPost("/", async (CreateDividendRequest req, AppDbContext db, AppQueries q) =>
        {
            var ticker = NormalizeTicker(req.Ticker);
            var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == ticker);
            if (company is null)
                return Results.NotFound($"Company {ticker} not found. Add it first.");

            if (req.AmountPerShare <= 0)
                return Results.BadRequest("AmountPerShare must be greater than 0.");

            if (req.Type != DividendType.Unknown)
            {
                var duplicate = await db.Dividends.AnyAsync(d =>
                    d.CompanyId == company.Id && d.FinancialYear == req.FinancialYear && d.Type == req.Type);
                if (duplicate)
                    return Results.Conflict($"{ticker} already has a {req.Type} dividend for {req.FinancialYear}.");
            }

            var dividend = new Dividend
            {
                Company = company,
                Type = req.Type,
                Status = req.Status ?? DividendStatus.Proposed,
                AmountPerShare = req.AmountPerShare,
                Currency = string.IsNullOrWhiteSpace(req.Currency) ? "NGN" : req.Currency.Trim().ToUpperInvariant(),
                FinancialYear = req.FinancialYear,
                DeclarationDate = req.DeclarationDate,
                QualificationDate = req.QualificationDate,
                ClosureDate = req.ClosureDate,
                PaymentDate = req.PaymentDate,
                AgmDate = req.AgmDate,
                Registrar = req.Registrar?.Trim(),
                Source = "Manual",
                SourceUrl = req.SourceUrl
            };

            db.Dividends.Add(dividend);
            await db.SaveChangesAsync();

            return Results.Created($"/api/companies/{ticker}/dividends", q.ToCalendarItem(dividend));
        }).RequireAuthorization(EditorPolicy);
    }
}
