using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using stockCheck.Models;

namespace stockCheck.Data;

// The DbContext is your "session" with the database.
// Each DbSet<T> becomes a table. IdentityDbContext adds the user/role/login tables for authentication.
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Dividend> Dividends => Set<Dividend>();
    public DbSet<Filing> Filings => Set<Filing>();
    public DbSet<ReportCard> ReportCards => Set<ReportCard>();
    public DbSet<MarketEvent> MarketEvents => Set<MarketEvent>();
    public DbSet<WatchlistItem> WatchlistItems => Set<WatchlistItem>();
    public DbSet<StockQuote> StockQuotes => Set<StockQuote>();
    public DbSet<MarketSnapshot> MarketSnapshots => Set<MarketSnapshot>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<NewsItem> NewsItems => Set<NewsItem>();

    // Fine-tune how the classes map to tables: lengths, indexes, relationships.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder); // Required: configures the Identity tables

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.Property(u => u.DisplayName).HasMaxLength(100);
        });

        modelBuilder.Entity<Company>(entity =>
        {
            entity.Property(c => c.Ticker).HasMaxLength(20);
            entity.Property(c => c.Name).HasMaxLength(200);
            entity.Property(c => c.ShortName).HasMaxLength(100);
            entity.Property(c => c.Sector).HasMaxLength(100);
            entity.Property(c => c.Board).HasMaxLength(50);

            // No two companies can have the same ticker.
            entity.HasIndex(c => c.Ticker).IsUnique();
        });

        modelBuilder.Entity<Dividend>(entity =>
        {
            entity.Property(d => d.AmountPerShare).HasPrecision(18, 4);
            entity.Property(d => d.Currency).HasMaxLength(3);
            entity.Property(d => d.Registrar).HasMaxLength(200);
            entity.Property(d => d.Source).HasMaxLength(100);
            entity.Property(d => d.SourceUrl).HasMaxLength(500);
            entity.Property(d => d.ExternalId).HasMaxLength(200);

            // Store enums as readable text ("Final") instead of numbers (1).
            entity.Property(d => d.Type).HasConversion<string>().HasMaxLength(20);
            entity.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);

            entity.HasOne(d => d.Company)
                  .WithMany(c => c.Dividends)
                  .HasForeignKey(d => d.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Not unique any more: feeds such as Kobo Terminal don't say Interim/Final, so several
            // "Unknown" dividends can share a year. Manual entry still checks for duplicates in code.
            entity.HasIndex(d => new { d.CompanyId, d.FinancialYear, d.Type });

            // Stops the sync service from importing the same feed item twice.
            entity.HasIndex(d => d.ExternalId).IsUnique();

            // Makes "upcoming dividends" queries fast.
            entity.HasIndex(d => d.QualificationDate);
        });

        modelBuilder.Entity<Filing>(entity =>
        {
            entity.Property(f => f.Title).HasMaxLength(300);
            entity.Property(f => f.Summary).HasMaxLength(1000);
            entity.Property(f => f.Url).HasMaxLength(500);
            entity.Property(f => f.Type).HasConversion<string>().HasMaxLength(30);

            entity.HasOne(f => f.Company)
                  .WithMany(c => c.Filings)
                  .HasForeignKey(f => f.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(f => f.FiledAt);
        });

        modelBuilder.Entity<ReportCard>(entity =>
        {
            entity.Property(r => r.PeriodLabel).HasMaxLength(30);
            entity.Property(r => r.Summary).HasMaxLength(1000);
            entity.Property(r => r.Editor).HasMaxLength(200);
            foreach (var light in new[] { "Momentum", "Quality", "Valuation", "Catalyst", "RedFlags" })
                entity.Property<Light>(light).HasConversion<string>().HasMaxLength(10);

            entity.HasOne(r => r.Company)
                  .WithMany(c => c.ReportCards)
                  .HasForeignKey(r => r.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(r => new { r.CompanyId, r.PublishedAt });
        });

        modelBuilder.Entity<MarketEvent>(entity =>
        {
            entity.Property(e => e.Title).HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.Type).HasConversion<string>().HasMaxLength(20);

            entity.HasOne(e => e.Company)
                  .WithMany()
                  .HasForeignKey(e => e.CompanyId)
                  .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(e => e.Date);
        });

        modelBuilder.Entity<StockQuote>(entity =>
        {
            entity.HasKey(q => q.CompanyId);
            entity.HasOne(q => q.Company)
                  .WithOne(c => c.Quote)
                  .HasForeignKey<StockQuote>(q => q.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);
            foreach (var p in new[] { "Price", "PreviousClose", "Open", "High", "Low" })
                entity.Property(p).HasPrecision(18, 4);
            entity.Property(q => q.ChangePercent).HasPrecision(9, 4);
            entity.Property(q => q.Value).HasPrecision(24, 2);
            entity.Property(q => q.MarketCap).HasPrecision(24, 2);
        });

        modelBuilder.Entity<MarketSnapshot>(entity =>
        {
            entity.HasIndex(m => m.TradeDate).IsUnique();
            entity.Property(m => m.Asi).HasPrecision(18, 4);
            entity.Property(m => m.AsiChangePercent).HasPrecision(9, 4);
            entity.Property(m => m.Value).HasPrecision(24, 2);
            entity.Property(m => m.MarketCap).HasPrecision(24, 2);
            entity.Property(m => m.SourceMarketStatus).HasMaxLength(20);
        });

        modelBuilder.Entity<Offer>(entity =>
        {
            entity.HasIndex(o => o.ExternalId).IsUnique();
            entity.Property(o => o.ExternalId).HasMaxLength(300);
            entity.Property(o => o.Name).HasMaxLength(300);
            entity.Property(o => o.Type).HasMaxLength(50);
            entity.Property(o => o.TypeLabel).HasMaxLength(100);
            entity.Property(o => o.Status).HasMaxLength(50);
            entity.Property(o => o.Issuer).HasMaxLength(300);
            entity.Property(o => o.SourceUrl).HasMaxLength(500);
            entity.Property(o => o.UnitPrice).HasPrecision(18, 4);
        });

        modelBuilder.Entity<NewsItem>(entity =>
        {
            entity.HasIndex(n => n.Url).IsUnique();
            entity.HasIndex(n => n.PublishedAt);
            entity.Property(n => n.Headline).HasMaxLength(500);
            entity.Property(n => n.Source).HasMaxLength(100);
            entity.Property(n => n.Url).HasMaxLength(1000);
        });

        modelBuilder.Entity<WatchlistItem>(entity =>
        {
            entity.Property(w => w.FairValue).HasPrecision(18, 4);
            entity.Property(w => w.BuyPrice).HasPrecision(18, 4);
            entity.Property(w => w.PositionSizePercent).HasPrecision(5, 2);
            entity.Property(w => w.FairValueNote).HasMaxLength(300);
            entity.Property(w => w.Catalyst).HasMaxLength(300);
            entity.Property(w => w.ProveMeWrong).HasMaxLength(500);

            entity.HasOne(w => w.User)
                  .WithMany(u => u.Watchlist)
                  .HasForeignKey(w => w.UserId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(w => w.Company)
                  .WithMany()
                  .HasForeignKey(w => w.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);

            // A user can watch each company once.
            entity.HasIndex(w => new { w.UserId, w.CompanyId }).IsUnique();
        });
    }
}
