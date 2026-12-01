namespace stockCheck.Models;

// Latest quote for one company (one row per company, overwritten on each price refresh).
// Prices are delayed (Kobo Terminal: 30-min delayed, refreshed during NGX trading hours).
public class StockQuote
{
    public int CompanyId { get; set; }                // Primary key + foreign key
    public Company Company { get; set; } = null!;

    public decimal Price { get; set; }
    public decimal? PreviousClose { get; set; }
    public decimal? ChangePercent { get; set; }
    public decimal? Open { get; set; }
    public decimal? High { get; set; }
    public decimal? Low { get; set; }
    public long? Volume { get; set; }
    public decimal? Value { get; set; }               // ₦ traded today
    public int? Trades { get; set; }
    public decimal? MarketCap { get; set; }
    public long? SharesOutstanding { get; set; }
    public DateOnly? TradeDate { get; set; }
    public DateTime AsOf { get; set; }                // When the source last refreshed (UTC)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Market-wide numbers for one trading day (ASI, market cap, breadth). One row per trade date.
public class MarketSnapshot
{
    public int Id { get; set; }
    public DateOnly TradeDate { get; set; }
    public decimal Asi { get; set; }                  // NGX All-Share Index
    public decimal? AsiChangePercent { get; set; }
    public long? Volume { get; set; }
    public int? Deals { get; set; }
    public decimal? Value { get; set; }
    public decimal? MarketCap { get; set; }
    public int? Advancers { get; set; }
    public int? Decliners { get; set; }
    public int? Unchanged { get; set; }
    public string? SourceMarketStatus { get; set; }   // What the feed said: "open" / "closed"
    public DateTime AsOf { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Public offers, rights issues and IPOs.
public class Offer
{
    public int Id { get; set; }
    public required string ExternalId { get; set; }   // name + start date, to upsert
    public required string Name { get; set; }
    public string? Type { get; set; }                 // e.g. "rights_issue", "ipo"
    public string? TypeLabel { get; set; }            // e.g. "Rights Issue"
    public string? Status { get; set; }               // e.g. "open", "closed"
    public decimal? UnitPrice { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? Issuer { get; set; }
    public string? SourceUrl { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// A business headline from a publisher RSS feed. Headline + link only — never the article text.
public class NewsItem
{
    public int Id { get; set; }
    public required string Headline { get; set; }
    public required string Source { get; set; }       // "Nairametrics", "BusinessDay"
    public required string Url { get; set; }          // Unique
    public DateTime PublishedAt { get; set; }         // UTC
    public List<string> Tickers { get; set; } = new(); // Companies the headline mentions
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
