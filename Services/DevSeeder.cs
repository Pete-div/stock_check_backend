using Microsoft.EntityFrameworkCore;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Development only: fills an empty database with the sample data shown in the app mock-ups,
// so every endpoint returns something before the real feeds are connected.
// Dates are relative to today so the sample never goes stale.
public static class DevSeeder
{
    public static async Task SeedAsync(AppDbContext db, NgxCalendar cal)
    {
        if (await db.Companies.AnyAsync()) return;

        var today = cal.Today;
        var now = DateTime.UtcNow;
        DateOnly BizDays(int n) { var d = today; for (var i = 0; i < n; i++) d = cal.NextBusinessDay(d); return d; }

        var wema = new Company { Ticker = "WEMABANK", Name = "Wema Bank Plc", ShortName = "Wema Bank", Sector = "Banking" };
        var zenith = new Company { Ticker = "ZENITHBANK", Name = "Zenith Bank Plc", ShortName = "Zenith Bank", Sector = "Banking" };
        var nascon = new Company { Ticker = "NASCON", Name = "NASCON Allied Industries Plc", ShortName = "NASCON Allied", Sector = "Consumer goods" };
        var okomu = new Company { Ticker = "OKOMUOIL", Name = "The Okomu Oil Palm Company Plc", ShortName = "Okomu Oil Palm", Sector = "Agriculture" };
        var gtco = new Company { Ticker = "GTCO", Name = "Guaranty Trust Holding Company Plc", ShortName = "GTCO", Sector = "Banking" };
        var uba = new Company { Ticker = "UBA", Name = "United Bank for Africa Plc", ShortName = "UBA", Sector = "Banking" };
        db.Companies.AddRange(wema, zenith, nascon, okomu, gtco, uba);

        db.Filings.AddRange(
            new Filing { Company = wema, Type = FilingType.Results, FiledAt = now.AddHours(-2), Title = "9M 2026 results",
                Summary = "Nine-month profit after tax up 72.6%. EPS was diluted by the rights issue." },
            new Filing { Company = zenith, Type = FilingType.Dividend, FiledAt = now.AddHours(-4), Title = "Interim dividend",
                Summary = "Interim dividend of ₦1.25 per share declared." },
            new Filing { Company = nascon, Type = FilingType.Agm, FiledAt = now.AddHours(-5), Title = "Notice of AGM",
                Summary = "AGM notice: shareholders vote on the final dividend and two board appointments." },
            new Filing { Company = okomu, Type = FilingType.Bonus, FiledAt = now.AddHours(-6), Title = "Proposed bonus issue",
                Summary = "Board proposes a bonus issue of 1 new share for every 5 held." });

        Dividend Interim(Company c, decimal amount, DateOnly qual, int payAfterDays, string? registrar) => new()
        {
            Company = c, Type = DividendType.Interim, Status = DividendStatus.Approved, AmountPerShare = amount,
            FinancialYear = today.Year, DeclarationDate = today.AddDays(-7), QualificationDate = qual,
            ClosureDate = cal.NextBusinessDay(qual), PaymentDate = qual.AddDays(payAfterDays),
            Registrar = registrar, Source = "Sample"
        };
        var gtcoQual = BizDays(2);
        var zenithQual = BizDays(5);
        var ubaQual = BizDays(9);
        db.Dividends.AddRange(
            Interim(gtco, 1.00m, gtcoQual, 12, null),
            Interim(zenith, 1.25m, zenithQual, 13, "Veritas Registrars"),
            Interim(uba, 2.00m, ubaQual, 10, "Africa Prudential Registrars"),
            new Dividend { Company = nascon, Type = DividendType.Final, Status = DividendStatus.Proposed, AmountPerShare = 1.50m,
                FinancialYear = today.Year - 1, AgmDate = today.AddDays(6), Source = "Sample" });

        db.ReportCards.AddRange(
            new ReportCard { Company = wema, AsOf = today.AddDays(-62), PeriodLabel = "9M 2026", Momentum = Light.Green,
                Quality = Light.Green, Valuation = Light.Amber, Catalyst = Light.Amber, RedFlags = Light.Amber,
                Summary = "Profit is growing strongly. Part of the EPS growth is diluted by the rights issue.", PublishedAt = now.AddHours(-1) },
            new ReportCard { Company = nascon, AsOf = today.AddDays(-62), PeriodLabel = "9M 2026", Momentum = Light.Amber,
                Quality = Light.Green, Valuation = Light.Green, Catalyst = Light.Green, RedFlags = Light.Green,
                Summary = "Sales are steady; the latest quarter slowed. The AGM next week votes on the final dividend.", PublishedAt = now.AddDays(-3) });

        db.MarketEvents.AddRange(
            new MarketEvent { Date = today.AddDays(2), Type = MarketEventType.Macro, Title = "Inflation figures (NBS CPI)",
                Description = "Monthly consumer price index release" },
            new MarketEvent { Date = today.AddDays(3), Type = MarketEventType.Macro, Title = "CBN MPC meeting",
                Description = "Interest-rate decision and communiqué" },
            new MarketEvent { Date = today.AddDays(6), Type = MarketEventType.Agm, Title = "NASCON AGM",
                Description = "Final dividend vote · virtual and in person", Company = nascon });

        await db.SaveChangesAsync();
    }
}
