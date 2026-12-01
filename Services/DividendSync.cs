using Microsoft.EntityFrameworkCore;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Pulls the dividend calendar from Kobo Terminal and upserts it into our database.
public class DividendSyncService(AppDbContext db, KoboTerminalClient kobo, ILogger<DividendSyncService> logger)
{
    public async Task<SyncResult> SyncFromKoboAsync(bool upcoming = true, CancellationToken ct = default)
    {
        var feed = await kobo.GetDividendsCalendarAsync(upcoming: upcoming, limit: 500, ct: ct);
        int created = 0, updated = 0, companiesCreated = 0;

        foreach (var item in feed.Dividends)
        {
            if (string.IsNullOrWhiteSpace(item.Symbol) || item.DividendPerShare <= 0) continue;
            var ticker = item.Symbol.Trim().ToUpperInvariant();

            var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == ticker, ct);
            if (company is null)
            {
                company = new Company { Ticker = ticker, Name = item.CompanyName?.Trim() ?? ticker };
                db.Companies.Add(company);
                companiesCreated++;
            }

            // NGX "qualification date" = the record date: you must be on the register at its close.
            var qualification = item.RecordDate ?? item.ExDividendDate;
            var externalId = $"KOBO:{ticker}:{qualification:yyyy-MM-dd}:{item.DividendPerShare:0.####}";

            var dividend = await db.Dividends.FirstOrDefaultAsync(d => d.ExternalId == externalId, ct);

            // Same dividend already entered by hand / another source? Link to it instead of duplicating.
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
                    Type = DividendType.Unknown,     // Feed doesn't say; editor sets Interim/Final later
                    Status = DividendStatus.Approved,
                    FinancialYear = (qualification ?? DateOnly.FromDateTime(DateTime.UtcNow)).Year,
                    Source = "KoboTerminal",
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

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Kobo dividend sync: {Created} created, {Updated} updated, {Companies} new companies",
            created, updated, companiesCreated);
        return new SyncResult(feed.Dividends.Count, created, updated, companiesCreated);
    }
}

public record SyncResult(int Received, int Created, int Updated, int CompaniesCreated);

// Runs the sync on a timer. Off unless "KoboTerminal:ApiKey" is set.
// Default every 6 hours = 4 calls/day, well inside the free plan's 100/day.
public class DividendSyncWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<DividendSyncWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(config["KoboTerminal:ApiKey"]))
        {
            logger.LogInformation("KoboTerminal:ApiKey not set; dividend sync job is off.");
            return;
        }

        var hours = config.GetValue("KoboTerminal:SyncEveryHours", 6.0);
        using var timer = new PeriodicTimer(TimeSpan.FromHours(hours));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<DividendSyncService>().SyncFromKoboAsync(ct: stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Kobo dividend sync failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
