using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Services;

namespace stockCheck.Endpoints;

// The "Today" screen.
public static class HomeEndpoints
{
    public const string NgxMarketUrl = "https://ngxgroup.com/exchange/data/equities-price-list/";

    public static void MapHomeEndpoints(this WebApplication app)
    {
        app.MapGet("/api/home", async (ClaimsPrincipal user, NgxCalendar cal, AppQueries q, AppDbContext db, CancellationToken ct) =>
        {
            var today = cal.Today;
            var userId = user.UserId();

            var calendar = await q.GetDividendCalendarAsync("open", null, null, ct);
            var yourCompanies = userId is null ? null : await q.GetWatchlistAsync(userId, ct);

            // News for the companies you watch; if none (or signed out), the latest headlines.
            var news = yourCompanies is { Count: > 0 }
                ? await q.GetNewsAsync(yourCompanies.Select(c => c.Ticker).ToList(), 5, ct)
                : [];
            if (news.Count == 0) news = await q.GetNewsAsync(null, 5, ct);

            return new HomeResponse(
                MarketEndpoints.ToResponse(cal.GetMarketStatus(), cal),
                await q.GetMarketPulseAsync(ct),
                NgxMarketUrl,
                await q.GetFilingsForDayAsync(today, 4, ct),
                calendar.Items.Take(3).ToList(),
                yourCompanies,
                await q.GetMoversAsync(5, ct),
                news,
                (await q.GetCalendarAsync(today, today.AddDays(7), null, ct)).Take(6).ToList());
        })
        .WithTags("Home")
        .WithSummary("Everything the Today screen needs in one call. Send a bearer token to include \"Your companies\".");
    }
}
