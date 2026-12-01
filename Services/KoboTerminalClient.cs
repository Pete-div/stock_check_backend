using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace stockCheck.Services;

// Typed HttpClient for the Kobo Terminal API (https://koboterminal.com/docs/api/dividends-calendar).
// Needs an API key: set it with
//   dotnet user-secrets set "KoboTerminal:ApiKey" "<your key>"
// Free plan: 100 requests/day, 10/min — so call it from the sync job, not on every user request.
public class KoboTerminalClient(HttpClient http, ILogger<KoboTerminalClient> logger)
{
    public async Task<KoboDividendsResponse> GetDividendsCalendarAsync(
        bool upcoming = true, DateOnly? from = null, DateOnly? to = null,
        string? symbol = null, int? limit = null, CancellationToken ct = default)
    {
        var query = new List<string> { $"upcoming={upcoming.ToString().ToLowerInvariant()}" };
        if (from is { } f) query.Add($"from={f:yyyy-MM-dd}");
        if (to is { } t) query.Add($"to={t:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(symbol)) query.Add($"symbol={Uri.EscapeDataString(symbol.Trim().ToUpperInvariant())}");
        if (limit is { } l) query.Add($"limit={Math.Clamp(l, 1, 500)}");

        var url = "api/ngxdata/dividends-calendar?" + string.Join('&', query);
        using var response = await http.GetAsync(url, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Kobo Terminal returned {Status}: {Body}", (int)response.StatusCode, body);
            throw new KoboTerminalException((int)response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<KoboDividendsResponse>(ct)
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
