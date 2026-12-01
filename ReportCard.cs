namespace stockCheck.Models;

// One published report card for a company: five traffic lights + the editor's summary.
// The latest row per company is the "current" card.
public class ReportCard
{
    public int Id { get; set; }

    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public DateOnly AsOf { get; set; }                // Period end the numbers cover
    public string? PeriodLabel { get; set; }          // e.g. "9M 2026"

    public Light Momentum { get; set; }               // 1. Earnings momentum
    public Light Quality { get; set; }                // 2. Earnings quality
    public Light Valuation { get; set; }              // 3. Valuation
    public Light Catalyst { get; set; }               // 4. Catalyst
    public Light RedFlags { get; set; }               // 5. Red flags

    public string? Summary { get; set; }              // Two-sentence analyst summary
    public string? Editor { get; set; }               // Who approved it
    public DateTime PublishedAt { get; set; } = DateTime.UtcNow;
}

public enum Light
{
    Green,
    Amber,
    Red,
    Unknown
}
