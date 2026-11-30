using stockCheck.Models;

namespace stockCheck.Contracts;

// DTOs (Data Transfer Objects) = the shapes your API sends and receives.
// We keep them separate from the database models so the API stays stable
// even if the database changes.

public record CreateCompanyRequest(string Ticker, string Name, string? Sector);

public record CompanyResponse(int Id, string Ticker, string Name, string? Sector);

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
    string? SourceUrl);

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
