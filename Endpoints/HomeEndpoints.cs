using System.Security.Claims;
using stockCheck.Contracts;
using stockCheck.Services;

namespace stockCheck.Endpoints;

// The "Today" screen.
public static class HomeEndpoints
{
    public const string NgxMarketUrl = "https://ngxgroup.com/exchange/data/equities-price-list/";

    public static void MapHomeEndpoints(this WebApplication app)
    {
        var market = app.MapGroup("/api/market").WithTags("Market");

        market.MapGet("/status", (NgxCalendar cal) => ToResponse(cal.GetMarketStatus()))
            .WithSummary("Is the NGX open right now? (session 10:00–14:30 WAT, business days only)");

        app.MapGet("/api/home", async (ClaimsPrincipal user, NgxCalendar cal, AppQueries q, CancellationToken ct) =>
        {
            var today = cal.Today;
            var userId = user.UserId();

            var calendar = await q.GetDividendCalendarAsync("open", null, null, ct);

            return new HomeResponse(
                ToResponse(cal.GetMarketStatus()),
                NgxMarketUrl,
                await q.GetFilingsForDayAsync(today, 4, ct),
                calendar.Items.Take(3).ToList(),
                userId is null ? null : await q.GetWatchlistAsync(userId, ct),
                (await q.GetCalendarAsync(today, today.AddDays(7), null, ct)).Take(6).ToList());
        })
        .WithTags("Home")
        .WithSummary("Everything the Today screen needs in one call. Send a bearer token to include \"Your companies\".");
    }

    private static MarketStatusResponse ToResponse(MarketStatus s) =>
        new(s.IsOpen, s.Label, s.Date, s.NowLagos, s.NextOpen);
}
