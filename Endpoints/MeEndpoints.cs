using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using stockCheck.Contracts;
using stockCheck.Data;
using stockCheck.Models;
using stockCheck.Services;
using static stockCheck.Endpoints.EndpointHelpers;

namespace stockCheck.Endpoints;

// The signed-in user's profile and watchlist ("Your companies"). All require a bearer token.
public static class MeEndpoints
{
    public static void MapMeEndpoints(this WebApplication app)
    {
        var me = app.MapGroup("/api/me").WithTags("Me").RequireAuthorization();

        me.MapGet("/", async (ClaimsPrincipal user, AppDbContext db, IAuthorizationService auth) =>
        {
            var userId = user.UserId()!;
            var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId);
            if (u is null) return Results.Unauthorized();
            var count = await db.WatchlistItems.CountAsync(w => w.UserId == userId);
            var isEditor = (await auth.AuthorizeAsync(user, EditorPolicy)).Succeeded;
            return Results.Ok(new MeResponse(u.Id, u.Email, u.DisplayName, u.IsPro, isEditor, count,
                u.IsPro ? int.MaxValue : AppQueries.FreeWatchlistLimit));
        });

        me.MapPatch("/", async (UpdateMeRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var userId = user.UserId()!;
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId);
            if (u is null) return Results.Unauthorized();
            u.DisplayName = req.DisplayName?.Trim();
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        var watchlist = me.MapGroup("/watchlist");

        // GET /api/me/watchlist  → "Your companies" with report-card lights and next event
        watchlist.MapGet("/", async (ClaimsPrincipal user, AppQueries q, CancellationToken ct) =>
            await q.GetWatchlistAsync(user.UserId()!, ct));

        // POST /api/me/watchlist  { "ticker": "WEMABANK" }
        watchlist.MapPost("/", async (AddWatchlistItemRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var userId = user.UserId()!;
            var ticker = NormalizeTicker(req.Ticker);
            var company = await db.Companies.FirstOrDefaultAsync(c => c.Ticker == ticker);
            if (company is null) return Results.NotFound($"Company {ticker} not found.");

            if (await db.WatchlistItems.AnyAsync(w => w.UserId == userId && w.CompanyId == company.Id))
                return Results.Conflict($"{ticker} is already on your watchlist.");

            var isPro = await db.Users.Where(u => u.Id == userId).Select(u => u.IsPro).FirstOrDefaultAsync();
            var count = await db.WatchlistItems.CountAsync(w => w.UserId == userId);
            if (!isPro && count >= AppQueries.FreeWatchlistLimit)
                return Results.Problem($"The free plan allows {AppQueries.FreeWatchlistLimit} stocks on a watchlist.",
                    statusCode: StatusCodes.Status403Forbidden, title: "Watchlist limit reached");

            db.WatchlistItems.Add(new WatchlistItem { UserId = userId, CompanyId = company.Id });
            await db.SaveChangesAsync();
            return Results.Created($"/api/me/watchlist/{ticker}", null);
        });

        // PUT /api/me/watchlist/WEMABANK/plan  → the five private plan lines
        watchlist.MapPut("/{ticker}/plan", async (string ticker, UpdatePlanRequest req, ClaimsPrincipal user, AppDbContext db) =>
        {
            var t = NormalizeTicker(ticker);
            var userId = user.UserId()!;
            var item = await db.WatchlistItems.FirstOrDefaultAsync(w => w.UserId == userId && w.Company.Ticker == t);
            if (item is null) return Results.NotFound($"{t} is not on your watchlist.");
            if (req.PositionSizePercent is < 0 or > 100) return Results.BadRequest("PositionSizePercent must be 0–100.");

            item.FairValue = req.FairValue;
            item.FairValueNote = req.FairValueNote?.Trim();
            item.BuyPrice = req.BuyPrice;
            item.Catalyst = req.Catalyst?.Trim();
            item.CatalystDate = req.CatalystDate;
            item.ProveMeWrong = req.ProveMeWrong?.Trim();
            item.PositionSizePercent = req.PositionSizePercent;
            item.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(AppQueries.ToPlan(item));
        });

        // DELETE /api/me/watchlist/WEMABANK
        watchlist.MapDelete("/{ticker}", async (string ticker, ClaimsPrincipal user, AppDbContext db) =>
        {
            var t = NormalizeTicker(ticker);
            var userId = user.UserId()!;
            var deleted = await db.WatchlistItems
                .Where(w => w.UserId == userId && w.Company.Ticker == t)
                .ExecuteDeleteAsync();
            return deleted == 0 ? Results.NotFound() : Results.NoContent();
        });
    }
}
