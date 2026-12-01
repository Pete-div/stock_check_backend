namespace stockCheck.Models;

// One row per dividend declaration (e.g. Zenith Bank FY2025 Final, ₦4.00 per share).
public class Dividend
{
    public int Id { get; set; }

    // Foreign key + navigation back to the company that declared it.
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public DividendType Type { get; set; }                         // Interim / Final / Special / Unknown
    public DividendStatus Status { get; set; } = DividendStatus.Proposed;

    public decimal AmountPerShare { get; set; }                    // Always use decimal for money, never double
    public string Currency { get; set; } = "NGN";
    public int FinancialYear { get; set; }                         // e.g. 2025

    // The key NGX dates. DateOnly = a date without a time.
    public DateOnly? DeclarationDate { get; set; }                 // When the board announced it
    public DateOnly? QualificationDate { get; set; }               // Must be on the register at close of this date
    public DateOnly? ClosureDate { get; set; }                     // Register closes
    public DateOnly? PaymentDate { get; set; }                     // Money hits your account
    public DateOnly? AgmDate { get; set; }                         // Shareholders approve final dividends here

    public string? Registrar { get; set; }                         // e.g. "Veritas Registrars"

    public string? Source { get; set; }                            // "Manual", "KoboTerminal", "NGX"…
    public string? SourceUrl { get; set; }                         // Link to the announcement, for verification

    // Stable id from an outside feed (e.g. "KOBO:ZENITHBANK:2026-12-08:1.25"), so a re-sync updates instead of duplicating.
    public string? ExternalId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public enum DividendType
{
    Interim,
    Final,
    Special,
    Unknown     // Imported from a feed that does not say which; an editor sets it later
}

public enum DividendStatus
{
    Proposed,   // Board recommended it
    Approved,   // Approved at AGM
    Paid,
    Cancelled
}
