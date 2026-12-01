namespace stockCheck.Models;

// One row per listed company on NGX (e.g. MTNN, ZENITHBANK, MAYBAKER).
public class Company
{
    public int Id { get; set; }                       // Primary key (EF Core picks up "Id" automatically)

    public required string Ticker { get; set; }       // e.g. "MTNN" – unique, always stored in UPPERCASE
    public required string Name { get; set; }         // e.g. "MTN Nigeria Communications Plc"
    public string? ShortName { get; set; }            // e.g. "Wema Bank" – what the app shows on cards
    public string? Sector { get; set; }               // e.g. "ICT" – the ? means it can be null
    public string? Board { get; set; }                // e.g. "Premium Board", "Main Board", "Growth Board"

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties.
    public List<Dividend> Dividends { get; set; } = new();
    public List<Filing> Filings { get; set; } = new();
    public List<ReportCard> ReportCards { get; set; } = new();
    public StockQuote? Quote { get; set; }
}
