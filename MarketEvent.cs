namespace stockCheck.Models;

// Market-wide dated events that are not tied to one company's dividend:
// NBS inflation release, CBN MPC meeting, expected results, etc. Feeds "This week".
public class MarketEvent
{
    public int Id { get; set; }

    public DateOnly Date { get; set; }
    public MarketEventType Type { get; set; }
    public required string Title { get; set; }       // e.g. "Inflation figures (NBS CPI)"
    public string? Description { get; set; }         // e.g. "Monthly consumer price index release"

    public int? CompanyId { get; set; }              // Optional: e.g. an expected results date
    public Company? Company { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum MarketEventType
{
    Macro,
    Results,
    Agm,
    Other
}
