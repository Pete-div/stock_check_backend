using Microsoft.EntityFrameworkCore;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Pulls the dividend calendar from Kobo Terminal and upserts it into our database.
public class DividendSyncService(AppDbContext db, KoboTerminalClient kobo, NgxCalendar cal, ILogger<DividendSyncService> logger)
{
    private const int PageSize = 500; // Kobo's maximum

    // Default: every dividend with an ex-date from 1 January of the current year onwards (past and upcoming).
    public async Task<SyncResult> SyncFromKoboAsync(DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default)
    {
        var start = from ?? new DateOnly(cal.Today.Year, 1, 1);
        var (items, duplicateIds) = MergeDuplicates(await FetchAllAsync(start, to, ct));

        // Cache companies so several dividends for a new company in one run don't create it twice.
        var companies = await db.Companies.ToDictionaryAsync(c => c.Ticker, ct);
        int created = 0, updated = 0, companiesCreated = 0;

        foreach (var (externalId, item) in items)
        {
            var ticker = item.Symbol.Trim().ToUpperInvariant();
            // Kobo sometimes sends the ticker as the company name; prefer a real name when one appears.
            var name = item.CompanyName?.Trim();
            var hasRealName = !string.IsNullOrEmpty(name) && !name.Equals(ticker, StringComparison.OrdinalIgnoreCase);
            if (!companies.TryGetValue(ticker, out var company))
            {
                company = new Company { Ticker = ticker, Name = hasRealName ? name! : ticker };
                db.Companies.Add(company);
                companies[ticker] = company;
                companiesCreated++;
            }
            else if (hasRealName && company.Name.Equals(ticker, StringComparison.OrdinalIgnoreCase))
            {
                company.Name = name!;
                company.UpdatedAt = DateTime.UtcNow;
            }

            // NGX "qualification date" = the record date: you must be on the register at its close.
            var qualification = item.RecordDate ?? item.ExDividendDate;

            var dividend = await db.Dividends.FirstOrDefaultAsync(d => d.ExternalId == externalId, ct);

            // Same dividend already entered by an editor? Link to it instead of duplicating.
            if (dividend is null && company.Id != 0)
            {
                dividend = await db.Dividends.FirstOrDefaultAsync(d =>
                    d.CompanyId == company.Id && d.ExternalId == null &&
                    d.QualificationDate == qualification && d.AmountPerShare == item.DividendPerShare, ct);
                if (dividend is not null) dividend.ExternalId = externalId;
            }

            if (dividend is not null && dividend.Source != "KoboTerminal")
            {
                // Editor-entered rows are the source of truth; only fill gaps.
                dividend.PaymentDate ??= item.PayDate;
                dividend.UpdatedAt = DateTime.UtcNow;
                updated++;
                continue;
            }

            if (dividend is null)
            {
                dividend = new Dividend
                {
                    Company = company,
                    Type = DividendType.Unknown,     // Kobo doesn't say Interim/Final; an editor can set it
                    Status = DividendStatus.Approved,
                    FinancialYear = (qualification ?? cal.Today).Year,
                    Source = "KoboTerminal",
                    SourceUrl = "https://koboterminal.com/docs/api/dividends-calendar",
                    ExternalId = externalId
                };
                db.Dividends.Add(dividend);
                created++;
            }
            else
            {
                updated++;
            }

            dividend.AmountPerShare = item.DividendPerShare;
            dividend.Currency = string.IsNullOrWhiteSpace(item.Currency) ? "NGN" : item.Currency.Trim().ToUpperInvariant();
            dividend.QualificationDate = qualification;
            dividend.PaymentDate = item.PayDate;
            dividend.UpdatedAt = DateTime.UtcNow;
        }

        // Remove rows an earlier sync stored for what turned out to be a duplicate feed entry.
        var removed = duplicateIds.Count == 0 ? 0 : await db.Dividends
            .Where(d => d.Source == "KoboTerminal" && d.ExternalId != null && duplicateIds.Contains(d.ExternalId))
            .ExecuteDeleteAsync(ct);

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Kobo dividend sync from {From}: {Received} received, {Merged} duplicates merged, {Created} created, " +
            "{Updated} updated, {Removed} old duplicates removed, {Companies} new companies",
            start, items.Count + duplicateIds.Count, duplicateIds.Count, created, updated, removed, companiesCreated);
        return new SyncResult(start, items.Count + duplicateIds.Count, duplicateIds.Count, created, updated, removed, companiesCreated);
    }

    // Kobo merges two feeds, so one dividend can appear twice: same ticker, amount, currency and
    // payment date, with qualification dates a few days apart. Keep the EARLIEST qualification date
    // (the safer "last day to buy") and report the others so stored copies can be removed.
    private static (Dictionary<string, KoboDividend> Kept, HashSet<string> DuplicateIds) MergeDuplicates(
        Dictionary<string, KoboDividend> items)
    {
        var kept = new Dictionary<string, KoboDividend>();
        var duplicates = new HashSet<string>();

        var groups = items.GroupBy(kv => (
            Symbol: kv.Value.Symbol.Trim().ToUpperInvariant(),
            kv.Value.DividendPerShare,
            Currency: (kv.Value.Currency ?? "NGN").Trim().ToUpperInvariant(),
            kv.Value.PayDate));

        foreach (var group in groups)
        {
            DateOnly? lastKept = null;
            foreach (var (id, item) in group.OrderBy(kv => kv.Value.RecordDate ?? kv.Value.ExDividendDate))
            {
                var q = item.RecordDate ?? item.ExDividendDate;
                var isDuplicate = group.Key.PayDate is not null && lastKept is { } k && q is { } d && d.DayNumber - k.DayNumber <= 5;
                if (isDuplicate) { duplicates.Add(id); continue; }
                kept[id] = item;
                lastKept = q;
            }
        }
        return (kept, duplicates);
    }

    // Kobo returns at most 500 rows per call and has no offset, so page by moving "from" forward
    // to the last ex-date received. Results are de-duplicated by our external id.
    private async Task<Dictionary<string, KoboDividend>> FetchAllAsync(DateOnly from, DateOnly? to, CancellationToken ct)
    {
        var result = new Dictionary<string, KoboDividend>();
        var pageFrom = from;
        for (var page = 0; page < 10; page++) // safety cap: 10 calls
        {
            var feed = await kobo.GetDividendsCalendarAsync(upcoming: false, from: pageFrom, to: to, limit: PageSize, ct: ct);
            foreach (var item in feed.Dividends)
            {
                if (string.IsNullOrWhiteSpace(item.Symbol) || item.DividendPerShare <= 0) continue;
                var q = item.RecordDate ?? item.ExDividendDate;
                result.TryAdd($"KOBO:{item.Symbol.Trim().ToUpperInvariant()}:{q:yyyy-MM-dd}:{item.DividendPerShare:0.####}", item);
            }

            if (feed.Dividends.Count < PageSize) break;
            var lastDate = feed.Dividends.Max(d => d.ExDividendDate ?? d.RecordDate) ?? pageFrom;
            if (lastDate <= pageFrom) break; // all 500 on one day; can't page further
            pageFrom = lastDate;
        }
        return result;
    }
}

public record SyncResult(DateOnly From, int Received, int DuplicatesMerged, int Created, int Updated, int OldDuplicatesRemoved, int CompaniesCreated);

// Runs the dividend sync like a cron job at fixed Lagos times (default 08:00 and 17:00 WAT = 2 Kobo
// requests a day). Users never trigger it: they read the copy saved in our database.
// Also runs once at startup if the Dividends table is empty. Off unless "KoboTerminal:ApiKey" is set.
public class DividendSyncWorker(IServiceScopeFactory scopes, IConfiguration config, NgxCalendar cal,
    ILogger<DividendSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(config["KoboTerminal:ApiKey"]))
        {
            logger.LogInformation("KoboTerminal:ApiKey not set; dividend sync job is off.");
            return;
        }

        var times = (config.GetSection("KoboTerminal:DividendSyncTimes").Get<string[]>() ?? ["08:00", "17:00"])
            .Select(t => TimeOnly.Parse(t, System.Globalization.CultureInfo.InvariantCulture))
            .OrderBy(t => t).ToArray();
        logger.LogInformation("Dividend sync scheduled daily at {Times} WAT", string.Join(", ", times));

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Dividends.AnyAsync(stoppingToken)) await RunAsync(stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = cal.NowLagos;
            var next = NextRun(now, times);
            logger.LogInformation("Next dividend sync at {Next:yyyy-MM-dd HH:mm} WAT", next);
            await Task.Delay(next - now, stoppingToken);
            await RunAsync(stoppingToken);
        }
    }

    private static DateTimeOffset NextRun(DateTimeOffset nowLagos, TimeOnly[] times)
    {
        var today = DateOnly.FromDateTime(nowLagos.DateTime);
        foreach (var day in new[] { today, today.AddDays(1) })
            foreach (var t in times)
            {
                var at = new DateTimeOffset(day.ToDateTime(t), NgxCalendar.LagosOffset);
                if (at > nowLagos) return at;
            }
        return new DateTimeOffset(today.AddDays(1).ToDateTime(times[0]), NgxCalendar.LagosOffset);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DividendSyncService>().SyncFromKoboAsync(ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Kobo dividend sync failed");
        }
    }
}
