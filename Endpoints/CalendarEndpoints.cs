using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

// "This week" and the full "Calendar" screen.
public static class CalendarEndpoints
{
    public static void MapCalendarEndpoints(this WebApplication app)
    {
        var calendar = app.MapGroup("/api/calendar").WithTags("Calendar");

        // GET /api/calendar/week
        calendar.MapGet("/week", async (NgxCalendar cal, AppQueries q, CancellationToken ct) =>
        {
            var today = cal.Today;
            return await q.GetCalendarAsync(today, today.AddDays(7), null, ct);
        })
        .WithSummary("Events in the next 7 days: macro releases, AGMs, qualification and payment dates.");

        // GET /api/calendar?from=2026-12-01&to=2026-12-31&watchlistOnly=true
        calendar.MapGet("/", async (DateOnly? from, DateOnly? to, bool? watchlistOnly,
            ClaimsPrincipal user, NgxCalendar cal, AppQueries q, CancellationToken ct) =>
        {
            var start = from ?? cal.Today;
            var end = to ?? start.AddDays(30);
            if (end < start) return Results.BadRequest("'to' must be on or after 'from'.");
            if (end.DayNumber - start.DayNumber > 366) return Results.BadRequest("Range can be at most one year.");

            string? userId = null;
            if (watchlistOnly == true)
            {
                userId = user.UserId();
                if (userId is null) return Results.Unauthorized();
            }
            return Results.Ok(await q.GetCalendarAsync(start, end, userId, ct));
        })
        .WithSummary("Events between two dates (default: next 30 days).");

        // POST /api/calendar/events  → editor adds an MPC meeting, CPI release, AGM, expected results…
        calendar.MapPost("/events", async (CreateMarketEventRequest req, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Title)) return Results.BadRequest("Title is required.");

            Company? company = null;
            if (!string.IsNullOrWhiteSpace(req.Ticker))
            {
                var t = NormalizeTicker(req.Ticker);
                company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == t);
                if (company is null) return Results.NotFound($"Company {t} not found.");
            }

            var ev = new MarketEvent
            {
                Date = req.Date,
                Type = req.Type,
                Title = req.Title.Trim(),
                Description = req.Description?.Trim(),
                Company = company
            };
            db.MarketEvents.Add(ev);
            await db.SaveChangesAsync();
            return Results.Created($"/api/calendar?from={req.Date:yyyy-MM-dd}&to={req.Date:yyyy-MM-dd}", ev.Id);
        }).RequireAuthorization(EditorPolicy);
    }
}
