using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace stockCheck.Services;

// Typed HttpClient for the Kobo Terminal API (https://koboterminal.com/docs/api/dividends-calendar).
// Needs an API key: set it with
//   dotnet user-secrets set "KoboTerminal:ApiKey" "<your key>"
// Free plan: 100 requests/day, 10/min — so call it from the sync job, not on every user request.
public class KoboTerminalClient(HttpClient http, ILogger<KoboTerminalClient> logger)
{
    // Tolerate numbers sent as strings ("12.5") by the feed.
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions =
        new(System.Text.Json.JsonSerializerDefaults.Web)
        {
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString
        };

    public async Task<KoboDividendsResponse> GetDividendsCalendarAsync(
        bool upcoming = true, DateOnly? from = null, DateOnly? to = null,
        string? symbol = null, int? limit = null, CancellationToken ct = default)
    {
        var query = new List<string> { $"upcoming={upcoming.ToString().ToLowerInvariant()}" };
        if (from is { } f) query.Add($"from={f:yyyy-MM-dd}");
        if (to is { } t) query.Add($"to={t:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(symbol)) query.Add($"symbol={Uri.EscapeDataString(symbol.Trim().ToUpperInvariant())}");
        if (limit is { } l) query.Add($"limit={Math.Clamp(l, 1, 500)}");

        return await GetAsync<KoboDividendsResponse>("api/ngxdata/dividends-calendar?" + string.Join('&', query), ct);
    }

    // All ~150 NGX equities (price, change, volume, market cap, sector, board) + the market summary. Free plan.
    public Task<KoboStocksResponse> GetStocksAsync(CancellationToken ct = default) =>
        GetAsync<KoboStocksResponse>("api/ngxdata/stocks", ct);

    // Is NGX open right now? Holiday-aware. Free plan.
    public Task<KoboMarketStatusResponse> GetMarketStatusAsync(CancellationToken ct = default) =>
        GetAsync<KoboMarketStatusResponse>("api/ngxdata/market-status", ct);

    // Open and recent public offers, rights issues and IPOs. Free plan.
    public Task<KoboOffersResponse> GetOffersAsync(CancellationToken ct = default) =>
        GetAsync<KoboOffersResponse>("api/ngxdata/offers", ct);

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Kobo Terminal {Url} returned {Status}: {Body}", url, (int)response.StatusCode, body);
            throw new KoboTerminalException((int)response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct)
               ?? throw new KoboTerminalException(502, "Empty response from Kobo Terminal");
    }
}

public class KoboTerminalException(int statusCode, string body)
    : Exception($"Kobo Terminal request failed ({statusCode})")
{
    public int StatusCode { get; } = statusCode;
    public string Body { get; } = body;
}

public record KoboDividendsResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("from")] string? From,
    [property: JsonPropertyName("to")] string? To,
    [property: JsonPropertyName("upcoming")] bool Upcoming,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("dividends")] List<KoboDividend> Dividends);

public record KoboDividend(
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("company_name")] string? CompanyName,
    [property: JsonPropertyName("ex_dividend_date")] DateOnly? ExDividendDate,
    [property: JsonPropertyName("record_date")] DateOnly? RecordDate,
    [property: JsonPropertyName("pay_date")] DateOnly? PayDate,
    [property: JsonPropertyName("dividend_per_share")] decimal DividendPerShare,
    [property: JsonPropertyName("currency")] string? Currency);

public record KoboStocksResponse(
    [property: JsonPropertyName("stocks")] List<KoboStock> Stocks,
    [property: JsonPropertyName("total")] int? Total,
    [property: JsonPropertyName("as_of")] DateTime? AsOf,
    [property: JsonPropertyName("market")] KoboMarket? Market);

public record KoboStock(
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("current_price")] decimal? CurrentPrice,
    [property: JsonPropertyName("previous_close")] decimal? PreviousClose,
    [property: JsonPropertyName("change_percent")] decimal? ChangePercent,
    [property: JsonPropertyName("open_price")] decimal? OpenPrice,
    [property: JsonPropertyName("high_price")] decimal? HighPrice,
    [property: JsonPropertyName("low_price")] decimal? LowPrice,
    [property: JsonPropertyName("value")] decimal? Value,
    [property: JsonPropertyName("trades")] int? Trades,
    [property: JsonPropertyName("volume")] long? Volume,
    [property: JsonPropertyName("market_cap")] decimal? MarketCap,
    [property: JsonPropertyName("shares_outstanding")] long? SharesOutstanding,
    [property: JsonPropertyName("sector")] string? Sector,
    [property: JsonPropertyName("market")] string? Market,
    [property: JsonPropertyName("trade_date")] DateTime? TradeDate);

public record KoboMarket(
    [property: JsonPropertyName("asi")] decimal? Asi,
    [property: JsonPropertyName("pct_change")] decimal? PctChange,
    [property: JsonPropertyName("volume")] long? Volume,
    [property: JsonPropertyName("deals")] int? Deals,
    [property: JsonPropertyName("value")] decimal? Value,
    [property: JsonPropertyName("market_cap")] decimal? MarketCap,
    [property: JsonPropertyName("advancers")] int? Advancers,
    [property: JsonPropertyName("decliners")] int? Decliners,
    [property: JsonPropertyName("unchanged")] int? Unchanged,
    [property: JsonPropertyName("trade_date")] DateTime? TradeDate,
    [property: JsonPropertyName("as_of")] DateTime? AsOf,
    [property: JsonPropertyName("market_status")] string? MarketStatus);

public record KoboMarketStatusResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("data")] KoboMarketStatus? Data);

public record KoboMarketStatus(
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("raw_status")] string? RawStatus,
    [property: JsonPropertyName("is_open")] bool IsOpen,
    [property: JsonPropertyName("holiday")] System.Text.Json.JsonElement? Holiday);

public record KoboOffersResponse(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("updated_at")] DateTime? UpdatedAt,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("data")] List<KoboOffer> Data);

public record KoboOffer(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("type_label")] string? TypeLabel,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("days_remaining")] int? DaysRemaining,
    [property: JsonPropertyName("unit_price")] decimal? UnitPrice,
    [property: JsonPropertyName("start_date")] string? StartDate,
    [property: JsonPropertyName("end_date")] string? EndDate,
    [property: JsonPropertyName("issuer")] string? Issuer,
    [property: JsonPropertyName("source_url")] string? SourceUrl);
