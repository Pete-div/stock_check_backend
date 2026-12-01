namespace stockCheck.Models;

// A disclosure filed on the NGX: results, dividend declaration, AGM notice, bonus issue…
// Drives the "Today's filings" list on the home screen.
public class Filing
{
    public int Id { get; set; }

    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public FilingType Type { get; set; }
    public DateTime FiledAt { get; set; }            // UTC
    public required string Title { get; set; }       // e.g. "9M 2026 results"
    public string? Summary { get; set; }             // Plain-language line written/approved by an editor
    public string? Url { get; set; }                 // Link to the NGX filing (PDF)

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum FilingType
{
    Results,
    Dividend,
    Agm,
    Bonus,
    Rights,
    DirectorDealing,
    Notice,
    Other
}
