using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

// Market pulse, prices, top movers, offers and news. All read from our database
// (filled by the background jobs), so users never spend the Kobo request quota.
public static class MarketEndpoints
{
    public static MarketStatusResponse ToResponse(MarketStatus s, NgxCalendar cal) =>
        new(s.Phase, s.IsOpen, s.Label, s.Date, s.NowLagos, s.NextOpen, s.ClosesAt,
            cal.PreOpen.ToString("HH:mm"), cal.SessionOpen.ToString("HH:mm"), cal.SessionClose.ToString("HH:mm"));

    public static void MapMarketEndpoints(this WebApplication app)
    {
        var market = app.MapGroup("/api/market").WithTags("Market");

        market.MapGet("/status", (NgxCalendar cal) => ToResponse(cal.GetMarketStatus(), cal))
            .WithSummary("Is the NGX pre-open, open or closed right now? Session times from appsettings Ngx:Session; holiday-aware.");

        market.MapGet("/", async (NgxCalendar cal, AppQueries q, CancellationToken ct) =>
            new { status = ToResponse(cal.GetMarketStatus(), cal), pulse = await q.GetMarketPulseAsync(ct) })
            .WithSummary("Market pulse: All-Share Index, day change, market cap, value traded, advancers vs decliners.");

        market.MapGet("/movers", async (int? count, AppQueries q, CancellationToken ct) =>
            await q.GetMoversAsync(Math.Clamp(count ?? 5, 1, 50), ct))
            .WithSummary("Top gainers and losers on the latest trading day, with a one-line 'why' when known.");

        var stocks = app.MapGroup("/api/stocks").WithTags("Stocks");

        // GET /api/stocks?sector=Banking&board=Main Board&search=bank&sort=change|value|volume|name|marketcap
        stocks.MapGet("/", async (string? sector, string? board, string? search, string? sort, AppQueries q, CancellationToken ct) =>
        {
            var query = q.Quotes();
            if (!string.IsNullOrWhiteSpace(sector))
            {
                var sec = sector.Trim().ToLower();
                query = query.Where(x => x.Company.Sector != null && x.Company.Sector.ToLower() == sec);
            }
            if (!string.IsNullOrWhiteSpace(board))
            {
                var b = board.Trim().ToLower();
                query = query.Where(x => x.Company.Board != null && x.Company.Board.ToLower() == b);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(x => x.Company.Ticker.ToLower().Contains(term) || x.Company.Name.ToLower().Contains(term));
            }
            query = (sort?.ToLowerInvariant()) switch
            {
                "change" => query.OrderByDescending(x => x.ChangePercent),
                "value" => query.OrderByDescending(x => x.Value),
                "volume" => query.OrderByDescending(x => x.Volume),
                "marketcap" => query.OrderByDescending(x => x.MarketCap),
                _ => query.OrderBy(x => x.Company.Ticker)
            };
            return await AppQueries.ProjectQuotes(query).ToListAsync(ct);
        })
        .WithSummary("Latest delayed quote for every NGX equity.");

        stocks.MapGet("/{ticker}", async (string ticker, AppQueries q, CancellationToken ct) =>
        {
            var t = NormalizeTicker(ticker);
            var quote = await AppQueries.ProjectQuotes(q.Quotes().Where(x => x.Company.Ticker == t)).FirstOrDefaultAsync(ct);
            return quote is null ? Results.NotFound() : Results.Ok(quote);
        })
        .WithSummary("Latest delayed quote for one stock.");

        app.MapGet("/api/offers", async (bool? openOnly, AppQueries q, CancellationToken ct) =>
            await q.GetOffersAsync(openOnly ?? true, ct))
            .WithTags("Offers")
            .WithSummary("Public offers, rights issues and IPOs (default: still open).");

        var news = app.MapGroup("/api/news").WithTags("News");

        // GET /api/news?ticker=ZENITHBANK&limit=20
        news.MapGet("/", async (string? ticker, int? limit, AppQueries q, CancellationToken ct) =>
            await q.GetNewsAsync(string.IsNullOrWhiteSpace(ticker) ? null : [NormalizeTicker(ticker)],
                Math.Clamp(limit ?? 30, 1, 100), ct))
            .WithSummary("Business headlines (headline, source, time, link only), newest first, optionally for one ticker.");

        news.MapGet("/mine", async (int? limit, ClaimsPrincipal user, AppDbContext db, AppQueries q, CancellationToken ct) =>
        {
            var userId = user.UserId()!;
            var tickers = await db.WatchlistItems.Where(w => w.UserId == userId).Select(w => w.Company.Ticker).ToListAsync(ct);
            return tickers.Count == 0 ? [] : await q.GetNewsAsync(tickers, Math.Clamp(limit ?? 30, 1, 100), ct);
        })
        .RequireAuthorization()
        .WithSummary("Headlines that mention the companies on your watchlist.");
    }
}
