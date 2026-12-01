using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

// "Today's filings" and its "See all" screen.
public static class FilingEndpoints
{
    public static void MapFilingEndpoints(this WebApplication app)
    {
        var filings = app.MapGroup("/api/filings").WithTags("Filings");

        // GET /api/filings/today
        filings.MapGet("/today", async (int? limit, NgxCalendar cal, AppQueries q, CancellationToken ct) =>
            await q.GetFilingsForDayAsync(cal.Today, Math.Clamp(limit ?? 50, 1, 200), ct))
            .WithSummary("Filings made today (Lagos time), newest first.");

        // GET /api/filings?date=2026-12-01&type=Results&ticker=WEMABANK&limit=50
        filings.MapGet("/", async (DateOnly? date, FilingType? type, string? ticker, int? limit,
            AppQueries q, CancellationToken ct) =>
        {
            var query = q.Filings();
            if (date is { } d)
            {
                var (start, end) = q.LagosDayInUtc(d);
                query = query.Where(f => f.FiledAt >= start && f.FiledAt < end);
            }
            if (type is { } t) query = query.Where(f => f.Type == t);
            if (!string.IsNullOrWhiteSpace(ticker))
            {
                var tk = NormalizeTicker(ticker);
                query = query.Where(f => f.Company.Ticker == tk);
            }
            return await AppQueries.Project(query, Math.Clamp(limit ?? 50, 1, 200)).ToListAsync(ct);
        })
        .WithSummary("Search filings, newest first.");

        // POST /api/filings  → editor adds a filing with its plain-language summary
        filings.MapPost("/", async (CreateFilingRequest req, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Title)) return Results.BadRequest("Title is required.");
            var ticker = NormalizeTicker(req.Ticker);
            var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == ticker);
            if (company is null) return Results.NotFound($"Company {ticker} not found.");

            var filing = new Filing
            {
                Company = company,
                Type = req.Type,
                Title = req.Title.Trim(),
                Summary = req.Summary?.Trim(),
                Url = req.Url,
                FiledAt = req.FiledAt?.ToUniversalTime() ?? DateTime.UtcNow
            };
            db.Filings.Add(filing);
            await db.SaveChangesAsync();

            return Results.Created($"/api/filings?ticker={ticker}", new FilingResponse(filing.Id, ticker,
                company.ShortName ?? company.Name, filing.Type, filing.FiledAt, filing.Title, filing.Summary, filing.Url));
        }).RequireAuthorization(EditorPolicy);
    }
}
