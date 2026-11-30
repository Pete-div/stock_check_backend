namespace stockCheck.Models;

// One row per listed company on NGX (e.g. MTNN, ZENITHBANK, MAYBAKER).
public class Company
{
    public int Id { get; set; }                       // Primary key (EF Core picks up "Id" automatically)

    public required string Ticker { get; set; }       // e.g. "MTNN" – unique, always stored in UPPERCASE
    public required string Name { get; set; }         // e.g. "MTN Nigeria Communications Plc"
    public string? Sector { get; set; }               // e.g. "ICT" – the ? means it can be null

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation property: one company has many dividends.
    public List<Dividend> Dividends { get; set; } = new();
}
