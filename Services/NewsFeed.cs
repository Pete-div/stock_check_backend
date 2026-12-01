using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using stockCheck.Data;
using stockCheck.Models;

namespace stockCheck.Services;

// Reads publisher RSS feeds and stores headline + link + time only (never article text),
// tagging each headline with the tickers it mentions.
public class NewsService(AppDbContext db, HttpClient http, IConfiguration config, ILogger<NewsService> logger)
{
    // Well-known names people use that differ from the listed name.
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["GTCO"] = ["GTCO", "GTBank", "Guaranty Trust"],
        ["ZENITHBANK"] = ["Zenith Bank"],
        ["ACCESSCORP"] = ["Access Holdings", "Access Bank", "Access Corporation"],
        ["FIRSTHOLDCO"] = ["First HoldCo", "FirstHoldCo", "FBN Holdings", "First Bank"],
        ["UBA"] = ["UBA", "United Bank for Africa"],
        ["FIDELITYBK"] = ["Fidelity Bank"],
        ["STANBIC"] = ["Stanbic IBTC"],
        ["WEMABANK"] = ["Wema Bank"],
        ["FCMB"] = ["FCMB"],
        ["MTNN"] = ["MTN Nigeria", "MTNN"],
        ["AIRTELAFRI"] = ["Airtel Africa"],
        ["DANGCEM"] = ["Dangote Cement"],
        ["BUACEMENT"] = ["BUA Cement"],
        ["BUAFOODS"] = ["BUA Foods"],
        ["WAPCO"] = ["Lafarge Africa", "Lafarge"],
        ["SEPLAT"] = ["Seplat"],
        ["ARADEL"] = ["Aradel"],
        ["NESTLE"] = ["Nestle Nigeria", "Nestlé Nigeria"],
        ["NB"] = ["Nigerian Breweries"],
        ["GUINNESS"] = ["Guinness Nigeria"],
        ["UNILEVER"] = ["Unilever Nigeria"],
        ["TRANSCORP"] = ["Transcorp"],
        ["NASCON"] = ["NASCON"],
        ["OKOMUOIL"] = ["Okomu"],
        ["PRESCO"] = ["Presco"],
        ["NGXGROUP"] = ["NGX Group"],
    };

    private static readonly Regex Suffixes = new(
        @"\b(plc|limited|ltd|nigeria|nig|holdings?|company|communications|group|the|of)\b\.?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public async Task<int> SyncAsync(CancellationToken ct = default)
    {
        var feeds = config.GetSection("News:Feeds").Get<NewsFeedConfig[]>() ?? [];
        var matchers = await BuildMatchersAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-config.GetValue("News:KeepDays", 14));
        var added = 0;

        foreach (var feed in feeds)
        {
            try
            {
                using var stream = await http.GetStreamAsync(feed.Url, ct);
                var doc = await XDocument.LoadAsync(stream, LoadOptions.None, ct);
                foreach (var item in doc.Descendants("item"))
                {
                    var title = System.Net.WebUtility.HtmlDecode(item.Element("title")?.Value ?? "").Trim();
                    var link = item.Element("link")?.Value.Trim();
                    if (title.Length == 0 || string.IsNullOrEmpty(link)) continue;
                    if (await db.NewsItems.AnyAsync(n => n.Url == link, ct)) continue;

                    var published = DateTime.TryParse(item.Element("pubDate")?.Value, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var p) ? p : DateTime.UtcNow;
                    if (published < cutoff) continue;

                    db.NewsItems.Add(new NewsItem
                    {
                        Headline = title.Length > 500 ? title[..500] : title,
                        Source = feed.Name,
                        Url = link,
                        PublishedAt = published,
                        Tickers = matchers.Where(m => m.Pattern.IsMatch(title)).Select(m => m.Ticker).Distinct().ToList()
                    });
                    added++;
                }
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "News feed {Feed} failed", feed.Name);
            }
        }

        var removed = await db.NewsItems.Where(n => n.PublishedAt < cutoff).ExecuteDeleteAsync(ct);
        logger.LogInformation("News sync: {Added} new headlines, {Removed} old removed", added, removed);
        return added;
    }

    private async Task<List<(string Ticker, Regex Pattern)>> BuildMatchersAsync(CancellationToken ct)
    {
        var companies = await db.Companies.AsNoTracking().Select(c => new { c.Ticker, c.Name }).ToListAsync(ct);
        var result = new List<(string, Regex)>();
        foreach (var c in companies)
        {
            var phrases = new List<string>();
            if (Aliases.TryGetValue(c.Ticker, out var a)) phrases.AddRange(a);

            // "Dangote Cement Plc" → "Dangote Cement". Only use names distinctive enough to avoid false matches.
            var core = Regex.Replace(Suffixes.Replace(c.Name, " "), @"\s+", " ").Trim();
            if (core.Length >= 6 && !core.Equals(c.Ticker, StringComparison.OrdinalIgnoreCase)) phrases.Add(core);
            if (phrases.Count == 0) continue;

            var pattern = @"\b(" + string.Join("|", phrases.Distinct().Select(Regex.Escape)) + @")\b";
            result.Add((c.Ticker, new Regex(pattern, RegexOptions.Compiled)));
        }
        return result;
    }
}

public record NewsFeedConfig(string Name, string Url);

public class NewsWorker(IServiceScopeFactory scopes, IConfiguration config, ILogger<NewsWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the price job create companies first, so headlines can be tagged.
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(config.GetValue("News:EveryMinutes", 30)));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<NewsService>().SyncAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "News job failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
