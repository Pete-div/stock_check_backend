using stockCheck.Models;
using stockCheck.Services;

namespace stockCheck.Contracts;

// DTOs (Data Transfer Objects) = the shapes your API sends and receives.
// We keep them separate from the database models so the API stays stable
// even if the database changes.

// ---------- Companies ----------
public record CreateCompanyRequest(string Ticker, string Name, string? Sector, string? ShortName = null);

public record CompanyResponse(int Id, string Ticker, string Name, string? ShortName, string? Sector);

// ---------- Dividends ----------
public record CreateDividendRequest(
    string Ticker,
    DividendType Type,
    decimal AmountPerShare,
    int FinancialYear,
    DateOnly? DeclarationDate,
    DateOnly? QualificationDate,
    DateOnly? ClosureDate,
    DateOnly? PaymentDate,
    DateOnly? AgmDate,
    DividendStatus? Status,
    string? SourceUrl,
    string? Registrar = null,
    string? Currency = null);

public record DividendResponse(
    int Id,
    string Ticker,
    string CompanyName,
    DividendType Type,
    DividendStatus Status,
    decimal AmountPerShare,
    string Currency,
    int FinancialYear,
    DateOnly? DeclarationDate,
    DateOnly? QualificationDate,
    DateOnly? ClosureDate,
    DateOnly? PaymentDate,
    DateOnly? AgmDate,
    string? Source,
    string? SourceUrl);

// Where a dividend is in its life, from today's point of view. Matches the app's tabs.
public enum DividendWindow
{
    Open,        // You can still buy and qualify
    ToBePaid,    // Buying window closed, payment not yet made
    Paid,        // Payment date has passed
    NotScheduled // No qualification date yet (e.g. proposed final awaiting AGM)
}

// One row of the dividend calendar (the "Dividends" screen).
public record DividendCalendarItem(
    int Id,
    string Ticker,
    string CompanyName,
    string? Sector,
    DividendType Type,
    DividendStatus Status,
    decimal AmountPerShare,
    string Currency,
    DateOnly? LastDayToBuy,          // Business day before qualification (T+1 settlement)
    DateOnly? QualificationDate,
    DateOnly? ClosureDate,
    DateOnly? PaymentDate,
    DateOnly? AgmDate,
    string? Registrar,
    DividendWindow Window,
    int? DaysLeftToBuy,              // Calendar days until LastDayToBuy (0 = today is the last day)
    string? DaysLeftLabel,           // "1 day left to buy"
    string? Source,
    string? SourceUrl);

public record DividendCalendarResponse(
    DateOnly Today,
    string SettlementNote,
    int OpenCount,
    int ToBePaidCount,
    int PaidCount,
    List<DividendCalendarItem> Items);

// ---------- Filings ----------
public record FilingResponse(
    int Id,
    string Ticker,
    string CompanyName,
    FilingType Type,
    DateTime FiledAt,
    string Title,
    string? Summary,
    string? Url);

public record CreateFilingRequest(
    string Ticker,
    FilingType Type,
    string Title,
    string? Summary,
    string? Url,
    DateTime? FiledAt);

// ---------- Report cards ----------
public record ReportCardResponse(
    int Id,
    string Ticker,
    DateOnly AsOf,
    string? PeriodLabel,
    Light Momentum,
    Light Quality,
    Light Valuation,
    Light Catalyst,
    Light RedFlags,
    string? Summary,
    DateTime PublishedAt);

public record CreateReportCardRequest(
    DateOnly AsOf,
    string? PeriodLabel,
    Light Momentum,
    Light Quality,
    Light Valuation,
    Light Catalyst,
    Light RedFlags,
    string? Summary);

// ---------- Calendar ("This week") ----------
public enum CalendarEventKind
{
    Macro,
    Agm,
    Qualification,
    Payment,
    Results,
    Other
}

public record CalendarEventResponse(
    DateOnly Date,
    CalendarEventKind Kind,
    string Title,
    string? Subtitle,
    string? Ticker);

public record CreateMarketEventRequest(
    DateOnly Date,
    MarketEventType Type,
    string Title,
    string? Description,
    string? Ticker);

// ---------- Watchlist ("Your companies") ----------
public record AddWatchlistItemRequest(string Ticker);

public record UpdatePlanRequest(
    decimal? FairValue,
    string? FairValueNote,
    decimal? BuyPrice,
    string? Catalyst,
    DateOnly? CatalystDate,
    string? ProveMeWrong,
    decimal? PositionSizePercent);

public record PlanResponse(
    decimal? FairValue,
    string? FairValueNote,
    decimal? BuyPrice,
    string? Catalyst,
    DateOnly? CatalystDate,
    string? ProveMeWrong,
    decimal? PositionSizePercent);

public record NextEventResponse(string Label, DateOnly? Date);

public record WatchedCompanyResponse(
    int Id,
    string Ticker,
    string Name,
    string? Sector,
    decimal? Price,
    decimal? ChangePercent,
    decimal? BuyPriceDistancePercent,   // +12 = price is 12% above your buy price
    string? BuyPriceLabel,              // "12% above your buy price"
    bool HasNewsToday,
    ReportCardResponse? ReportCard,
    NextEventResponse? NextEvent,
    PlanResponse Plan);

// ---------- Me ----------
public record MeResponse(string Id, string? Email, string? DisplayName, bool IsPro, bool IsEditor, int WatchlistCount, int WatchlistLimit);

public record UpdateMeRequest(string? DisplayName);

// ---------- Home ("Today" screen) ----------
public record MarketStatusResponse(
    MarketPhase Phase,            // PreOpen | Open | Closed
    bool IsOpen,
    string Label,                 // "NGX open · closes 4:00 pm WAT"
    DateOnly Date,
    DateTimeOffset NowLagos,
    DateTimeOffset? NextOpen,
    DateTimeOffset? ClosesAt,
    string PreOpen,               // "09:30"
    string Open,                  // "10:00"
    string Close);                // "16:00"

public record HomeResponse(
    MarketStatusResponse Market,
    MarketPulseResponse? MarketPulse,
    string NgxMarketUrl,
    List<FilingResponse> TodaysFilings,            // Needs Kobo Starter (disclosures) or editor entry
    List<DividendCalendarItem> Dividends,
    List<WatchedCompanyResponse>? YourCompanies,   // null when not signed in
    MoversResponse TopMovers,
    List<NewsResponse> News,                       // Your companies' news when signed in, else latest
    List<CalendarEventResponse> ThisWeek);

// ---------- Market data ----------
public record MarketPulseResponse(
    DateOnly TradeDate,
    decimal Asi,
    decimal? AsiChangePercent,
    decimal? MarketCap,
    decimal? Value,
    long? Volume,
    int? Deals,
    int? Advancers,
    int? Decliners,
    int? Unchanged,
    DateTime AsOf,
    string DelayNote);

public record StockQuoteResponse(
    string Ticker,
    string Name,
    string? Sector,
    string? Board,
    decimal Price,
    decimal? PreviousClose,
    decimal? ChangePercent,
    decimal? Open,
    decimal? High,
    decimal? Low,
    long? Volume,
    decimal? Value,
    int? Trades,
    decimal? MarketCap,
    DateOnly? TradeDate,
    DateTime AsOf);

public record MoverResponse(
    string Ticker,
    string Name,
    decimal Price,
    decimal ChangePercent,
    decimal? Value,
    string? Why);                      // One-line reason when known (news, dividend)

public record MoversResponse(DateOnly? TradeDate, List<MoverResponse> Gainers, List<MoverResponse> Losers);

public record OfferResponse(
    int Id,
    string Name,
    string? Type,
    string? TypeLabel,
    string? Status,
    decimal? UnitPrice,
    DateOnly? StartDate,
    DateOnly? EndDate,
    int? DaysRemaining,
    string? Issuer,
    string? SourceUrl);

public record NewsResponse(
    int Id,
    string Headline,
    string Source,
    string Url,
    DateTime PublishedAt,
    List<string> Tickers);
