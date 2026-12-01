using Microsoft.AspNetCore.Identity;

namespace stockCheck.Models;

// The signed-in user. IdentityUser already has Id, Email, PasswordHash…
public class AppUser : IdentityUser
{
    public string? DisplayName { get; set; }
    public bool IsPro { get; set; }                   // Free tier: 5 watched stocks; Pro: unlimited
    public List<WatchlistItem> Watchlist { get; set; } = new();
}

// "Your companies": one row per stock a user watches, with their private five plan lines.
public class WatchlistItem
{
    public int Id { get; set; }

    public required string UserId { get; set; }
    public AppUser User { get; set; } = null!;

    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    // The five plan lines (all optional, private to the user).
    public decimal? FairValue { get; set; }
    public string? FairValueNote { get; set; }
    public decimal? BuyPrice { get; set; }
    public string? Catalyst { get; set; }
    public DateOnly? CatalystDate { get; set; }
    public string? ProveMeWrong { get; set; }
    public decimal? PositionSizePercent { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
