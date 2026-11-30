using Microsoft.EntityFrameworkCore;
using stockCheck.Models;

namespace stockCheck.Data;

// The DbContext is your "session" with the database.
// Each DbSet<T> becomes a table.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Dividend> Dividends => Set<Dividend>();

    // Fine-tune how the classes map to tables: lengths, indexes, relationships.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Company>(entity =>
        {
            entity.Property(c => c.Ticker).HasMaxLength(20);
            entity.Property(c => c.Name).HasMaxLength(200);
            entity.Property(c => c.Sector).HasMaxLength(100);

            // No two companies can have the same ticker.
            entity.HasIndex(c => c.Ticker).IsUnique();
        });

        modelBuilder.Entity<Dividend>(entity =>
        {
            entity.Property(d => d.AmountPerShare).HasPrecision(18, 4);
            entity.Property(d => d.Currency).HasMaxLength(3);
            entity.Property(d => d.Source).HasMaxLength(100);
            entity.Property(d => d.SourceUrl).HasMaxLength(500);

            // Store enums as readable text ("Final") instead of numbers (1).
            entity.Property(d => d.Type).HasConversion<string>().HasMaxLength(20);
            entity.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);

            entity.HasOne(d => d.Company)
                  .WithMany(c => c.Dividends)
                  .HasForeignKey(d => d.CompanyId)
                  .OnDelete(DeleteBehavior.Cascade);

            // Stops the sync service from importing the same dividend twice.
            entity.HasIndex(d => new { d.CompanyId, d.FinancialYear, d.Type }).IsUnique();

            // Makes "upcoming dividends" queries fast.
            entity.HasIndex(d => d.QualificationDate);
        });
    }
}
