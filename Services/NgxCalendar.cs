namespace stockCheck.Services;

// NGX trading-day rules: weekends + Nigerian public holidays are non-business days.
// Session times come from appsettings "Ngx:Session" (pre-open, open, close). Settlement is T+1 (since 1 June 2026), so the
// last day to buy for a dividend is one business day before the qualification date.
public class NgxCalendar
{
    public static readonly TimeSpan LagosOffset = TimeSpan.FromHours(1); // WAT, no daylight saving
    public TimeOnly PreOpen { get; }      // Pre-market: orders can be entered, no trades yet
    public TimeOnly SessionOpen { get; }  // Trading starts
    public TimeOnly SessionClose { get; } // Trading ends

    private readonly HashSet<DateOnly> _holidays;
    private readonly TimeProvider _time;

    private readonly MarketState _state;

    public NgxCalendar(IConfiguration config, TimeProvider time, MarketState state)
    {
        _time = time;
        _state = state;
        // Holidays come from appsettings "Ngx:Holidays". Islamic holidays are only fixed when the
        // Federal Government announces them, so an editor must keep this list up to date.
        _holidays = config.GetSection("Ngx:Holidays").Get<DateOnly[]>()?.ToHashSet() ?? [];

        TimeOnly Read(string key, TimeOnly fallback) =>
            TimeOnly.TryParse(config[$"Ngx:Session:{key}"], System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : fallback;
        PreOpen = Read("PreOpen", new TimeOnly(9, 30));
        SessionOpen = Read("Open", new TimeOnly(10, 0));
        SessionClose = Read("Close", new TimeOnly(16, 0));
    }

    public DateTimeOffset NowLagos => _time.GetUtcNow().ToOffset(LagosOffset);
    public DateOnly Today => DateOnly.FromDateTime(NowLagos.DateTime);

    public bool IsHoliday(DateOnly date) => _holidays.Contains(date);

    public bool IsBusinessDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(date)
        && !(_state.CheckedDate == date && _state.KoboSaysTradingDay == false); // unscheduled closure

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
        var tradingDay = IsBusinessDay(today);

        if (tradingDay && time >= SessionOpen && time < SessionClose)
            return new MarketStatus(MarketPhase.Open, true, $"NGX open · closes {Fmt(SessionClose)} WAT", today, now, null,
                At(today, SessionClose));

        if (tradingDay && time >= PreOpen && time < SessionOpen)
            return new MarketStatus(MarketPhase.PreOpen, false, $"NGX pre-open · trading starts {Fmt(SessionOpen)} WAT", today, now,
                At(today, SessionOpen), null);

        // Closed: work out the next opening.
        var nextDay = tradingDay && time < SessionOpen ? today : NextBusinessDay(today);
        var label = nextDay == today
            ? $"NGX opens {Fmt(SessionOpen)} WAT (pre-open from {Fmt(PreOpen)})"
            : _state.CheckedDate == today && _state.HolidayName is { } h
                ? $"NGX closed today ({h}) · opens {nextDay:ddd d MMM}, {Fmt(SessionOpen)} WAT"
                : $"NGX closed · opens {nextDay:ddd d MMM}, {Fmt(SessionOpen)} WAT";
        return new MarketStatus(MarketPhase.Closed, false, label, today, now, At(nextDay, SessionOpen), null);
    }

    private static DateTimeOffset At(DateOnly day, TimeOnly time) => new(day.ToDateTime(time), LagosOffset);

    // 16:00 → "4:00 pm", 09:30 → "9:30 am"
    private static string Fmt(TimeOnly t) =>
        t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
}

public enum MarketPhase
{
    PreOpen,
    Open,
    Closed
}

public record MarketStatus(MarketPhase Phase, bool IsOpen, string Label, DateOnly Date, DateTimeOffset NowLagos,
    DateTimeOffset? NextOpen, DateTimeOffset? ClosesAt);
