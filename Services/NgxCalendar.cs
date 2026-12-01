namespace stockCheck.Services;

// NGX trading-day rules: weekends + Nigerian public holidays are non-business days.
// Trading session 10:00–14:30 WAT. Settlement is T+1 (since 1 June 2026), so the
// last day to buy for a dividend is one business day before the qualification date.
public class NgxCalendar
{
    public static readonly TimeSpan LagosOffset = TimeSpan.FromHours(1); // WAT, no daylight saving
    public static readonly TimeOnly SessionOpen = new(10, 0);
    public static readonly TimeOnly SessionClose = new(14, 30);

    private readonly HashSet<DateOnly> _holidays;
    private readonly TimeProvider _time;

    public NgxCalendar(IConfiguration config, TimeProvider time)
    {
        _time = time;
        // Holidays come from appsettings "Ngx:Holidays". Islamic holidays are only fixed when the
        // Federal Government announces them, so an editor must keep this list up to date.
        _holidays = config.GetSection("Ngx:Holidays").Get<DateOnly[]>()?.ToHashSet() ?? [];
    }

    public DateTimeOffset NowLagos => _time.GetUtcNow().ToOffset(LagosOffset);
    public DateOnly Today => DateOnly.FromDateTime(NowLagos.DateTime);

    public bool IsHoliday(DateOnly date) => _holidays.Contains(date);

    public bool IsBusinessDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(date);

    public DateOnly PreviousBusinessDay(DateOnly date)
    {
        var d = date.AddDays(-1);
        while (!IsBusinessDay(d)) d = d.AddDays(-1);
        return d;
    }

    public DateOnly NextBusinessDay(DateOnly date)
    {
        var d = date.AddDays(1);
        while (!IsBusinessDay(d)) d = d.AddDays(1);
        return d;
    }

    // T+1: you must buy by close of the business day before qualification.
    public DateOnly? LastDayToBuy(DateOnly? qualificationDate) =>
        qualificationDate is { } q ? PreviousBusinessDay(q) : null;

    // Business days from today until the last day to buy (0 = today is the last day).
    public int? BusinessDaysLeftToBuy(DateOnly? lastDayToBuy)
    {
        if (lastDayToBuy is not { } last) return null;
        var today = Today;
        if (last < today) return null;
        var count = 0;
        for (var d = today; d < last; d = d.AddDays(1))
            if (IsBusinessDay(d.AddDays(1))) count++;
        return count;
    }

    public MarketStatus GetMarketStatus()
    {
        var now = NowLagos;
        var today = DateOnly.FromDateTime(now.DateTime);
        var time = TimeOnly.FromDateTime(now.DateTime);

        if (IsBusinessDay(today) && time >= SessionOpen && time < SessionClose)
            return new MarketStatus(true, "NGX open · closes 2:30 pm WAT", today, now, null);

        // Work out the next opening.
        var nextDay = IsBusinessDay(today) && time < SessionOpen ? today : NextBusinessDay(today);
        var nextOpen = new DateTimeOffset(nextDay.ToDateTime(SessionOpen), LagosOffset);
        var label = nextDay == today
            ? "NGX opens 10:00 am WAT"
            : $"NGX closed · opens {nextDay:ddd d MMM}, 10:00 am WAT";
        return new MarketStatus(false, label, today, now, nextOpen);
    }
}

public record MarketStatus(bool IsOpen, string Label, DateOnly Date, DateTimeOffset NowLagos, DateTimeOffset? NextOpen);
