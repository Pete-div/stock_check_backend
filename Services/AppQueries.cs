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

    // view: all | open | to-be-paid | paid. "all" covers the last 90 days of payments plus everything ahead.
    public async Task<DividendCalendarResponse> GetDividendCalendarAsync(
        string? view, string? ticker, string? userId, CancellationToken ct = default)
    {
        var today = cal.Today;
        var since = today.AddDays(-90);

        var query = db.Dividends.AsNoTracking().Include(d => d.Company)
            .Where(d => d.Status != DividendStatus.Cancelled)
            .Where(d => d.QualificationDate >= since || d.PaymentDate >= since);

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
            _ => all.Where(i => i.Window != DividendWindow.NotScheduled)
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
            .Include(w => w.Company)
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

        return items.Select(w =>
        {
            cards.TryGetValue(w.CompanyId, out var card);
            return new WatchedCompanyResponse(
                w.Id, w.Company.Ticker, w.Company.ShortName ?? w.Company.Name, w.Company.Sector,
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
}
