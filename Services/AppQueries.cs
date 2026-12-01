using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Read-side queries shared by several endpoints (home screen, dividends screen, watchlist).
public class AppQueries(AppDbContext db, NgxCalendar cal)
{
    public const int FreeWatchlistLimit = 5;

    // ---------- Dividends ----------

    public DividendCalendarItem ToCalendarItem(Dividend d)
    {
        var today = cal.Today;
        var lastDay = cal.LastDayToBuy(d.QualificationDate);

        DividendWindow window;
        if (lastDay is null) window = DividendWindow.NotScheduled;
        else if (lastDay >= today) window = DividendWindow.Open;
        else if (d.PaymentDate is { } pay && pay < today || d.Status == DividendStatus.Paid) window = DividendWindow.Paid;
        else window = DividendWindow.ToBePaid;

        int? daysLeft = window == DividendWindow.Open ? lastDay!.Value.DayNumber - today.DayNumber : null;
        var label = daysLeft switch
        {
            null => null,
            0 => "Last day to buy is today",
            1 => "1 day left to buy",
            var n => $"{n} days left to buy"
        };

        return new DividendCalendarItem(
            d.Id, d.Company.Ticker, d.Company.ShortName ?? d.Company.Name, d.Company.Sector,
            d.Type, d.Status, d.AmountPerShare, d.Currency,
            lastDay, d.QualificationDate, d.ClosureDate, d.PaymentDate, d.AgmDate, d.Registrar,
            window, daysLeft, label, d.Source, d.SourceUrl);
    }

    // view: all | open | to-be-paid | paid. With no dates, returns every dividend in the database.
    // year / from / to filter on the qualification date.
    public async Task<DividendCalendarResponse> GetDividendCalendarAsync(
        string? view, string? ticker, string? userId, CancellationToken ct = default,
        int? year = null, DateOnly? from = null, DateOnly? to = null)
    {
        var today = cal.Today;

        var query = db.Dividends.AsNoTracking().Include(d => d.Company)
            .Where(d => d.Status != DividendStatus.Cancelled);

        if (year is { } y)
        {
            var (yStart, yEnd) = (new DateOnly(y, 1, 1), new DateOnly(y, 12, 31));
            query = query.Where(d => d.QualificationDate >= yStart && d.QualificationDate <= yEnd);
        }
        if (from is { } f) query = query.Where(d => d.QualificationDate >= f);
        if (to is { } t2) query = query.Where(d => d.QualificationDate <= t2);

        if (!string.IsNullOrWhiteSpace(ticker))
        {
            var t = ticker.Trim().ToUpperInvariant();
            query = query.Where(d => d.Company.Ticker == t);
        }

        if (userId is not null)
            query = query.Where(d => db.WatchlistItems.Any(w => w.UserId == userId && w.CompanyId == d.CompanyId));

        var all = (await query.ToListAsync(ct)).Select(ToCalendarItem).ToList();

        var filtered = (view?.Trim().ToLowerInvariant()) switch
        {
            "open" => all.Where(i => i.Window == DividendWindow.Open),
            "to-be-paid" or "tobepaid" => all.Where(i => i.Window == DividendWindow.ToBePaid),
            "paid" => all.Where(i => i.Window == DividendWindow.Paid),
            _ => all
        };

        // Open first (soonest deadline first), then to-be-paid (soonest payment), then paid (most recent first).
        var items = filtered
            .OrderBy(i => i.Window)
            .ThenBy(i => i.Window == DividendWindow.Paid ? -(i.PaymentDate?.DayNumber ?? 0) : i.LastDayToBuy?.DayNumber ?? int.MaxValue)
            .ThenBy(i => i.PaymentDate)
            .ToList();

        return new DividendCalendarResponse(
            today,
            "NGX trades settle the next business day (T+1). To receive a dividend you must buy on or before the last day to buy, which is the business day before the qualification date.",
            all.Count(i => i.Window == DividendWindow.Open),
            all.Count(i => i.Window == DividendWindow.ToBePaid),
            all.Count(i => i.Window == DividendWindow.Paid),
            items);
    }

    // ---------- Filings ----------

    // Filter on the Filing entity first, then call Project() — EF can't translate filters on the DTO.
    public IQueryable<Filing> Filings() => db.Filings.AsNoTracking();

    public static IQueryable<FilingResponse> Project(IQueryable<Filing> query, int limit) =>
        query.OrderByDescending(f => f.FiledAt)
            .Take(limit)
            .Select(f => new FilingResponse(f.Id, f.Company.Ticker, f.Company.ShortName ?? f.Company.Name,
                f.Type, f.FiledAt, f.Title, f.Summary, f.Url));

    public (DateTime StartUtc, DateTime EndUtc) LagosDayInUtc(DateOnly date)
    {
        var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), NgxCalendar.LagosOffset).UtcDateTime;
        return (start, start.AddDays(1));
    }

    public async Task<List<FilingResponse>> GetFilingsForDayAsync(DateOnly date, int limit, CancellationToken ct = default)
    {
        var (start, end) = LagosDayInUtc(date);
        return await Project(Filings().Where(f => f.FiledAt >= start && f.FiledAt < end), limit).ToListAsync(ct);
    }

    // ---------- Calendar ("This week") ----------

    public async Task<List<CalendarEventResponse>> GetCalendarAsync(DateOnly from, DateOnly to, string? userId, CancellationToken ct = default)
    {
        var events = new List<CalendarEventResponse>();

        var marketEvents = await db.MarketEvents.AsNoTracking().Include(e => e.Company)
            .Where(e => e.Date >= from && e.Date <= to)
            .ToListAsync(ct);
        foreach (var e in marketEvents)
        {
            var kind = e.Type switch
            {
                MarketEventType.Macro => CalendarEventKind.Macro,
                MarketEventType.Agm => CalendarEventKind.Agm,
                MarketEventType.Results => CalendarEventKind.Results,
                _ => CalendarEventKind.Other
            };
            events.Add(new CalendarEventResponse(e.Date, kind, e.Title, e.Description, e.Company?.Ticker));
        }

        var dividendQuery = db.Dividends.AsNoTracking().Include(d => d.Company)
            .Where(d => d.Status != DividendStatus.Cancelled)
            .Where(d => (d.QualificationDate >= from && d.QualificationDate <= to)
                     || (d.PaymentDate >= from && d.PaymentDate <= to)
                     || (d.AgmDate >= from && d.AgmDate <= to));
        if (userId is not null)
            dividendQuery = dividendQuery.Where(d => db.WatchlistItems.Any(w => w.UserId == userId && w.CompanyId == d.CompanyId));

        foreach (var d in await dividendQuery.ToListAsync(ct))
        {
            var name = d.Company.ShortName ?? d.Company.Name;
            if (d.QualificationDate is { } q && q >= from && q <= to)
                events.Add(new CalendarEventResponse(q, CalendarEventKind.Qualification, $"{name} qualification date",
                    $"Last day to buy: {cal.LastDayToBuy(q):ddd d MMM}", d.Company.Ticker));
            if (d.PaymentDate is { } p && p >= from && p <= to)
                events.Add(new CalendarEventResponse(p, CalendarEventKind.Payment, $"{name} dividend payment",
                    $"{d.Currency} {d.AmountPerShare:0.00##} per share", d.Company.Ticker));
            // Skip the AGM if an editor already added it as a market event (it usually has more detail).
            if (d.AgmDate is { } a && a >= from && a <= to &&
                !events.Any(e => e.Kind == CalendarEventKind.Agm && e.Date == a && e.Ticker == d.Company.Ticker))
                events.Add(new CalendarEventResponse(a, CalendarEventKind.Agm, $"{name} AGM", null, d.Company.Ticker));
        }

        return events.OrderBy(e => e.Date).ThenBy(e => e.Kind).ToList();
    }

    // ---------- Watchlist ("Your companies") ----------

    public static ReportCardResponse ToResponse(ReportCard r) =>
        new(r.Id, r.Company.Ticker, r.AsOf, r.PeriodLabel, r.Momentum, r.Quality, r.Valuation, r.Catalyst, r.RedFlags,
            r.Summary, r.PublishedAt);

    public static PlanResponse ToPlan(WatchlistItem w) =>
        new(w.FairValue, w.FairValueNote, w.BuyPrice, w.Catalyst, w.CatalystDate, w.ProveMeWrong, w.PositionSizePercent);

    public async Task<List<WatchedCompanyResponse>> GetWatchlistAsync(string userId, CancellationToken ct = default)
    {
        var today = cal.Today;
        var items = await db.WatchlistItems.AsNoTracking()
            .Include(w => w.Company).ThenInclude(c => c.Quote)
            .Where(w => w.UserId == userId)
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(ct);
        if (items.Count == 0) return [];

        var companyIds = items.Select(i => i.CompanyId).ToList();

        // Latest report card per company.
        var cards = (await db.ReportCards.AsNoTracking().Include(r => r.Company)
                .Where(r => companyIds.Contains(r.CompanyId))
                .ToListAsync(ct))
            .GroupBy(r => r.CompanyId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.PublishedAt).First());

        var dividends = await db.Dividends.AsNoTracking()
            .Where(d => companyIds.Contains(d.CompanyId) && d.Status != DividendStatus.Cancelled)
            .Where(d => d.QualificationDate >= today || d.PaymentDate >= today || d.AgmDate >= today)
            .ToListAsync(ct);

        var marketEvents = await db.MarketEvents.AsNoTracking()
            .Where(e => e.CompanyId != null && companyIds.Contains(e.CompanyId.Value) && e.Date >= today)
            .ToListAsync(ct);

        var tickers = items.Select(i => i.Company.Ticker).ToList();
        var (dayStart, dayEnd) = LagosDayInUtc(today);
        var newsToday = (await db.NewsItems.AsNoTracking()
                .Where(n => n.PublishedAt >= dayStart && n.PublishedAt < dayEnd)
                .Where(n => n.Tickers.Any(t => tickers.Contains(t)))
                .Select(n => n.Tickers)
                .ToListAsync(ct))
            .SelectMany(t => t).ToHashSet();
        var (filingStart, filingEnd) = (dayStart, dayEnd);
        var filingsToday = await db.Filings.AsNoTracking()
            .Where(f => companyIds.Contains(f.CompanyId) && f.FiledAt >= filingStart && f.FiledAt < filingEnd)
            .Select(f => f.CompanyId).Distinct().ToListAsync(ct);

        return items.Select(w =>
        {
            cards.TryGetValue(w.CompanyId, out var card);
            var price = w.Company.Quote?.Price;
            decimal? distance = price is { } p && w.BuyPrice is { } b && b > 0 ? Math.Round((p - b) / b * 100, 1) : null;
            var label = distance switch
            {
                null => null,
                0 => "At your buy price",
                > 0 => $"{distance:0.#}% above your buy price",
                _ => $"{-distance:0.#}% below your buy price"
            };
            return new WatchedCompanyResponse(
                w.Id, w.Company.Ticker, w.Company.ShortName ?? w.Company.Name, w.Company.Sector,
                price, w.Company.Quote?.ChangePercent, distance, label,
                newsToday.Contains(w.Company.Ticker) || filingsToday.Contains(w.CompanyId),
                card is null ? null : ToResponse(card),
                NextEvent(w.CompanyId, card, dividends, marketEvents, today),
                ToPlan(w));
        }).ToList();
    }

    private NextEventResponse? NextEvent(int companyId, ReportCard? card, List<Dividend> dividends,
        List<MarketEvent> marketEvents, DateOnly today)
    {
        // A card refreshed today is the most useful thing to say.
        if (card is not null && DateOnly.FromDateTime(card.PublishedAt.Add(NgxCalendar.LagosOffset)) == today)
            return new NextEventResponse("Report card updated · Today", today);

        var candidates = new List<(DateOnly Date, string Label)>();
        foreach (var d in dividends.Where(d => d.CompanyId == companyId))
        {
            var lastDay = cal.LastDayToBuy(d.QualificationDate);
            if (lastDay is { } l && l >= today) candidates.Add((l, "Last day to buy"));
            else if (d.QualificationDate is { } q && q >= today) candidates.Add((q, "Qualification date"));
            if (d.PaymentDate is { } p && p >= today) candidates.Add((p, "Dividend payment"));
            if (d.AgmDate is { } a && a >= today) candidates.Add((a, "AGM"));
        }
        foreach (var e in marketEvents.Where(e => e.CompanyId == companyId))
            candidates.Add((e.Date, e.Type switch
            {
                MarketEventType.Agm => "AGM",
                MarketEventType.Results => "Results expected",
                _ => e.Title
            }));

        if (candidates.Count == 0) return null;
        var next = candidates.OrderBy(c => c.Date).First();
        return new NextEventResponse($"{next.Label} · {next.Date:ddd d MMM}", next.Date);
    }

    // ---------- Market data ----------

    public const string DelayNote = "Prices delayed 30 min. Source: Kobo Terminal / NGX.";

    public async Task<MarketPulseResponse?> GetMarketPulseAsync(CancellationToken ct = default)
    {
        var m = await db.MarketSnapshots.AsNoTracking().OrderByDescending(x => x.TradeDate).FirstOrDefaultAsync(ct);
        return m is null ? null : new MarketPulseResponse(m.TradeDate, m.Asi, m.AsiChangePercent, m.MarketCap, m.Value,
            m.Volume, m.Deals, m.Advancers, m.Decliners, m.Unchanged, m.AsOf, DelayNote);
    }

    // Filter on the StockQuote entity first, then call ProjectQuotes() — EF can't translate filters on the DTO.
    public IQueryable<StockQuote> Quotes() => db.StockQuotes.AsNoTracking();

    public static IQueryable<StockQuoteResponse> ProjectQuotes(IQueryable<StockQuote> query) =>
        query.Select(q => new StockQuoteResponse(
            q.Company.Ticker, q.Company.ShortName ?? q.Company.Name, q.Company.Sector, q.Company.Board,
            q.Price, q.PreviousClose, q.ChangePercent, q.Open, q.High, q.Low, q.Volume, q.Value, q.Trades,
            q.MarketCap, q.TradeDate, q.AsOf));

    // Top gainers and losers on the latest trading day, each with a one-line "why" when we know one.
    public async Task<MoversResponse> GetMoversAsync(int count, CancellationToken ct = default)
    {
        var latest = await db.StockQuotes.MaxAsync(q => (DateOnly?)q.TradeDate, ct);
        if (latest is null) return new MoversResponse(null, [], []);

        var traded = db.StockQuotes.AsNoTracking().Include(q => q.Company)
            .Where(q => q.TradeDate == latest && q.ChangePercent != null && q.ChangePercent != 0);
        var gainers = await traded.Where(q => q.ChangePercent > 0)
            .OrderByDescending(q => q.ChangePercent).ThenByDescending(q => q.Value).Take(count).ToListAsync(ct);
        var losers = await traded.Where(q => q.ChangePercent < 0)
            .OrderBy(q => q.ChangePercent).ThenByDescending(q => q.Value).Take(count).ToListAsync(ct);

        var tickers = gainers.Concat(losers).Select(q => q.Company.Ticker).ToList();
        var reasons = await GetReasonsAsync(tickers, latest.Value, ct);

        MoverResponse Map(StockQuote q) => new(q.Company.Ticker, q.Company.ShortName ?? q.Company.Name, q.Price,
            q.ChangePercent!.Value, q.Value, reasons.GetValueOrDefault(q.Company.Ticker));
        return new MoversResponse(latest, gainers.Select(Map).ToList(), losers.Select(Map).ToList());
    }

    private async Task<Dictionary<string, string>> GetReasonsAsync(List<string> tickers, DateOnly day, CancellationToken ct)
    {
        var reasons = new Dictionary<string, string>();
        var (start, end) = LagosDayInUtc(day);

        // 1. A filing that day (results, dividend…)
        foreach (var f in await db.Filings.AsNoTracking().Include(f => f.Company)
                     .Where(f => tickers.Contains(f.Company.Ticker) && f.FiledAt >= start && f.FiledAt < end)
                     .OrderByDescending(f => f.FiledAt).ToListAsync(ct))
            reasons.TryAdd(f.Company.Ticker, f.Summary ?? f.Title);

        // 2. A dividend whose last day to buy is near
        foreach (var d in await db.Dividends.AsNoTracking().Include(d => d.Company)
                     .Where(d => tickers.Contains(d.Company.Ticker) && d.QualificationDate >= day && d.QualificationDate <= day.AddDays(14))
                     .ToListAsync(ct))
            reasons.TryAdd(d.Company.Ticker,
                $"Dividend {d.Currency} {d.AmountPerShare:0.00##}: last day to buy {cal.LastDayToBuy(d.QualificationDate):ddd d MMM}");

        // 3. In the news that day
        foreach (var n in await db.NewsItems.AsNoTracking()
                     .Where(n => n.PublishedAt >= start && n.PublishedAt < end && n.Tickers.Any(t => tickers.Contains(t)))
                     .OrderByDescending(n => n.PublishedAt).ToListAsync(ct))
            foreach (var t in n.Tickers.Where(tickers.Contains))
                reasons.TryAdd(t, $"In the news: {n.Headline}");

        return reasons;
    }

    public async Task<List<NewsResponse>> GetNewsAsync(IReadOnlyCollection<string>? tickers, int limit, CancellationToken ct = default)
    {
        var query = db.NewsItems.AsNoTracking();
        if (tickers is { Count: > 0 }) query = query.Where(n => n.Tickers.Any(t => tickers.Contains(t)));
        return await query.OrderByDescending(n => n.PublishedAt).Take(limit)
            .Select(n => new NewsResponse(n.Id, n.Headline, n.Source, n.Url, n.PublishedAt, n.Tickers))
            .ToListAsync(ct);
    }

    public async Task<List<OfferResponse>> GetOffersAsync(bool openOnly, CancellationToken ct = default)
    {
        var today = cal.Today;
        var query = db.Offers.AsNoTracking();
        if (openOnly) query = query.Where(o => o.EndDate == null || o.EndDate >= today);
        var rows = await query.OrderBy(o => o.EndDate).ToListAsync(ct);
        return rows.Select(o => new OfferResponse(o.Id, o.Name, o.Type, o.TypeLabel, o.Status, o.UnitPrice, o.StartDate,
            o.EndDate, o.EndDate is { } e && e >= today ? e.DayNumber - today.DayNumber : null, o.Issuer, o.SourceUrl)).ToList();
    }
}
