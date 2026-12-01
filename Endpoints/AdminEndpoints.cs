using stockCheck.Services;

namespace stockCheck.Endpoints;

// Editor-only tools for pulling data from outside feeds.
public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Admin (editors)")
            .RequireAuthorization(EndpointHelpers.EditorPolicy);

        // Raw pass-through to Kobo Terminal, to inspect what the feed returns. Uses your Kobo quota.
        admin.MapGet("/kobo/dividends-calendar", async (bool? upcoming, DateOnly? from, DateOnly? to,
            string? symbol, int? limit, KoboTerminalClient kobo, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await kobo.GetDividendsCalendarAsync(upcoming ?? true, from, to, symbol, limit, ct));
            }
            catch (KoboTerminalException ex)
            {
                return Results.Problem(ex.Body, statusCode: ex.StatusCode == 429 ? 429 : 502, title: ex.Message);
            }
        })
        .WithSummary("Proxy to GET https://koboterminal.com/api/ngxdata/dividends-calendar (needs KoboTerminal:ApiKey).");

        // Import Kobo's dividend calendar into our database now (the background job also does this every few hours).
        admin.MapPost("/sync/kobo-dividends", async (DateOnly? from, DateOnly? to, DividendSyncService sync, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await sync.SyncFromKoboAsync(from, to, ct));
            }
            catch (KoboTerminalException ex)
            {
                return Results.Problem(ex.Body, statusCode: ex.StatusCode == 429 ? 429 : 502, title: ex.Message);
            }
        })
        .WithSummary("Pull every Kobo Terminal dividend with an ex-date from 'from' (default: 1 January this year) and upsert it.");

        admin.MapPost("/sync/kobo-prices", async (MarketDataService svc, CancellationToken ct) =>
        {
            try { return Results.Ok(await svc.SyncPricesAsync(ct)); }
            catch (KoboTerminalException ex) { return Results.Problem(ex.Body, statusCode: ex.StatusCode == 429 ? 429 : 502, title: ex.Message); }
        })
        .WithSummary("Refresh all stock prices + market summary now (1 Kobo request).");

        admin.MapPost("/sync/kobo-offers", async (MarketDataService svc, CancellationToken ct) =>
        {
            try { return Results.Ok(new { offers = await svc.SyncOffersAsync(ct) }); }
            catch (KoboTerminalException ex) { return Results.Problem(ex.Body, statusCode: ex.StatusCode == 429 ? 429 : 502, title: ex.Message); }
        })
        .WithSummary("Refresh offers, rights issues and IPOs now (1 Kobo request).");

        admin.MapPost("/sync/news", async (NewsService svc, CancellationToken ct) =>
            Results.Ok(new { added = await svc.SyncAsync(ct) }))
            .WithSummary("Read the RSS feeds now.");
    }
}
