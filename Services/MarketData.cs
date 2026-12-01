using System.Globalization;
using Microsoft.EntityFrameworkCore;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Remembers what Kobo said about today (e.g. an unscheduled holiday), so market status
// is right even when the holiday isn't in our appsettings list.
public class MarketState
{
    public DateOnly? CheckedDate { get; set; }
    public bool? KoboSaysTradingDay { get; set; }
    public string? HolidayName { get; set; }
}

// Loads prices, market summary and offers from Kobo Terminal into our database.
public class MarketDataService(AppDbContext db, KoboTerminalClient kobo, NgxCalendar cal, MarketState state,
    ILogger<MarketDataService> logger)
{
    // One Kobo call: all equities + the market summary.
    public async Task<PriceSyncResult> SyncPricesAsync(CancellationToken ct = default)
    {
        var feed = await kobo.GetStocksAsync(ct);
        var companies = await db.Companies.Include(c => c.Quote).ToDictionaryAsync(c => c.Ticker, ct);
        int created = 0, quotes = 0;
        var asOf = feed.AsOf?.ToUniversalTime() ?? DateTime.UtcNow;

        foreach (var s in feed.Stocks)
        {
            if (string.IsNullOrWhiteSpace(s.Symbol) || s.CurrentPrice is null) continue;
            var ticker = s.Symbol.Trim().ToUpperInvariant();
            var name = s.Name?.Trim();
            var hasRealName = !string.IsNullOrEmpty(name) && !name.Equals(ticker, StringComparison.OrdinalIgnoreCase);

            if (!companies.TryGetValue(ticker, out var company))
            {
                company = new Company { Ticker = ticker, Name = hasRealName ? name! : ticker };
                db.Companies.Add(company);
                companies[ticker] = company;
                created++;
            }
            if (hasRealName && company.Name.Equals(ticker, StringComparison.OrdinalIgnoreCase)) company.Name = name!;
            if (!string.IsNullOrWhiteSpace(s.Sector)) company.Sector = TidySector(s.Sector);
            if (!string.IsNullOrWhiteSpace(s.Market)) company.Board = s.Market.Trim();
            company.UpdatedAt = DateTime.UtcNow;

            var q = company.Quote ??= new StockQuote { Company = company };
            q.Price = s.CurrentPrice.Value;
            q.PreviousClose = s.PreviousClose;
            q.ChangePercent = s.ChangePercent;
            q.Open = s.OpenPrice;
            q.High = s.HighPrice;
            q.Low = s.LowPrice;
            q.Volume = s.Volume;
            q.Value = s.Value;
            q.Trades = s.Trades;
            q.MarketCap = s.MarketCap;
            q.SharesOutstanding = s.SharesOutstanding;
            q.TradeDate = s.TradeDate is { } td ? DateOnly.FromDateTime(td) : null;
            q.AsOf = asOf;
            q.UpdatedAt = DateTime.UtcNow;
            quotes++;
        }

        if (feed.Market is { Asi: { } asi } m)
        {
            var tradeDate = m.TradeDate is { } d ? DateOnly.FromDateTime(d) : cal.Today;
            var snap = await db.MarketSnapshots.FirstOrDefaultAsync(x => x.TradeDate == tradeDate, ct);
            if (snap is null) db.MarketSnapshots.Add(snap = new MarketSnapshot { TradeDate = tradeDate });
            snap.Asi = asi;
            snap.AsiChangePercent = m.PctChange;
            snap.Volume = m.Volume;
            snap.Deals = m.Deals;
            snap.Value = m.Value;
            snap.MarketCap = m.MarketCap;
            snap.Advancers = m.Advancers;
            snap.Decliners = m.Decliners;
            snap.Unchanged = m.Unchanged;
            snap.SourceMarketStatus = m.MarketStatus;
            snap.AsOf = m.AsOf?.ToUniversalTime() ?? asOf;
            snap.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Kobo price sync: {Quotes} quotes, {Created} new companies", quotes, created);
        return new PriceSyncResult(quotes, created, asOf);
    }

    // One Kobo call: is today a trading day (catches unscheduled holidays)?
    public async Task CheckTradingDayAsync(CancellationToken ct = default)
    {
        var res = await kobo.GetMarketStatusAsync(ct);
        var holiday = res.Data?.Holiday is { ValueKind: not (System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined) } h
            ? (h.ValueKind == System.Text.Json.JsonValueKind.String ? h.GetString() : h.ToString())
            : null;
        state.CheckedDate = cal.Today;
        state.HolidayName = holiday;
        state.KoboSaysTradingDay = holiday is null;
        logger.LogInformation("Kobo market status: {Status} ({Raw}), holiday: {Holiday}",
            res.Data?.Status, res.Data?.RawStatus, holiday ?? "none");
    }

    // One Kobo call: public offers, rights issues, IPOs.
    public async Task<int> SyncOffersAsync(CancellationToken ct = default)
    {
        var feed = await kobo.GetOffersAsync(ct);
        foreach (var o in feed.Data)
        {
            if (string.IsNullOrWhiteSpace(o.Name)) continue;
            var start = ParseDate(o.StartDate);
            var externalId = $"{o.Name.Trim()}|{start:yyyy-MM-dd}";
            var offer = await db.Offers.FirstOrDefaultAsync(x => x.ExternalId == externalId, ct);
            if (offer is null) db.Offers.Add(offer = new Offer { ExternalId = externalId, Name = o.Name.Trim() });
            offer.Type = o.Type;
            offer.TypeLabel = o.TypeLabel;
            offer.Status = o.Status;
            offer.UnitPrice = o.UnitPrice;
            offer.StartDate = start;
            offer.EndDate = ParseDate(o.EndDate);
            offer.Issuer = o.Issuer;
            offer.SourceUrl = o.SourceUrl;
            offer.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Kobo offers sync: {Count} offers", feed.Data.Count);
        return feed.Data.Count;
    }

    private static DateOnly? ParseDate(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? DateOnly.FromDateTime(d) : null;

    // "INDUSTRIAL GOODS" → "Industrial Goods"; short acronyms like "ICT" stay as they are.
    private static string TidySector(string sector)
    {
        var t = sector.Trim();
        if (t.Length <= 4) return t.ToUpperInvariant();
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant());
    }
}

public record PriceSyncResult(int Quotes, int CompaniesCreated, DateTime AsOf);

// Schedules the Kobo calls to stay well inside the free plan (100 requests/day):
//   • prices every 30 min from pre-open to close (default 09:30–16:00 WAT) ≈ 14 calls
//   • one end-of-day price load 30 min after close (16:30 WAT)  1 call
//   • market-status check each business day at pre-open (09:30) 1 call
//   • offers once a day                                         1 call
// (Dividend sync runs separately: every 6 hours = 4 calls.)
public class MarketDataWorker(IServiceScopeFactory scopes, IConfiguration config, NgxCalendar cal, MarketState state,
    ILogger<MarketDataWorker> logger) : BackgroundService
{

    private DateTime _lastPriceSync = DateTime.MinValue;
    private DateOnly? _eodDoneFor;
    private DateOnly? _offersDoneFor;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(config["KoboTerminal:ApiKey"]))
        {
            logger.LogInformation("KoboTerminal:ApiKey not set; market data job is off.");
            return;
        }

        var minutes = config.GetValue("KoboTerminal:PriceEveryMinutes", 30);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await TickAsync(TimeSpan.FromMinutes(minutes), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Market data job failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task TickAsync(TimeSpan priceEvery, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<MarketDataService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = cal.NowLagos;
        var today = DateOnly.FromDateTime(now.DateTime);
        var time = TimeOnly.FromDateTime(now.DateTime);
        var businessDay = cal.IsBusinessDay(today);
        var statusCheckAt = cal.PreOpen;
        var endOfDayAt = cal.SessionClose.AddMinutes(30);

        // First run with an empty table: load once so the app has data straight away.
        if (_lastPriceSync == DateTime.MinValue && !await db.StockQuotes.AnyAsync(ct))
        {
            await svc.SyncPricesAsync(ct);
            _lastPriceSync = DateTime.UtcNow;
        }

        if (businessDay && time >= statusCheckAt && state.CheckedDate != today)
            await svc.CheckTradingDayAsync(ct);

        if (_offersDoneFor != today)
        {
            await svc.SyncOffersAsync(ct);
            _offersDoneFor = today;
        }

        var tradingDay = businessDay && state.KoboSaysTradingDay != false;
        var inSession = tradingDay && time >= cal.PreOpen && time <= cal.SessionClose;
        if (inSession && DateTime.UtcNow - _lastPriceSync >= priceEvery)
        {
            await svc.SyncPricesAsync(ct);
            _lastPriceSync = DateTime.UtcNow;
        }

        if (tradingDay && time >= endOfDayAt && _eodDoneFor != today)
        {
            // Skip if prices were already loaded after today's end-of-day time (e.g. before an app restart).
            var eodUtc = new DateTimeOffset(today.ToDateTime(endOfDayAt), NgxCalendar.LagosOffset).UtcDateTime;
            if (await db.StockQuotes.AnyAsync(q => q.UpdatedAt >= eodUtc, ct))
            {
                _eodDoneFor = today;
                return;
            }

            await svc.SyncPricesAsync(ct);
            _lastPriceSync = DateTime.UtcNow;
            _eodDoneFor = today;
        }
    }
}
