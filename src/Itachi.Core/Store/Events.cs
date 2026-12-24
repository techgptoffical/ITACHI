using System.Text.Json;
using System.Threading.Channels;

namespace Itachi.Core.Store;

public sealed record Event(long Id, DateTimeOffset At, string Type, Origin Origin, string Source, JsonElement Payload);

/// <summary>Persist first, then notify. A subscriber that throws or stalls can never lose or block an event.</summary>
public sealed class EventLog(Db db, IClock clock)
{
    readonly List<(string Prefix, Channel<Event> Queue)> _subs = [];
    readonly Lock _gate = new();
    public event Action<string, Exception>? Failed;

    public Event? Publish(string type, object? payload = null, Origin origin = Origin.System, string source = "core", string? dedupe = null)
    {
        var at = clock.Now;
        var body = Json.Write(payload ?? new { });
        var id = db.Scalar("INSERT INTO events(at,type,origin,source,payload,dedupe) VALUES($at,$type,$origin,$source,$body,$dedupe) ON CONFLICT(dedupe) DO NOTHING RETURNING id",
            new { at, type, origin, source, body, dedupe });
        if (id == null) return null; // already seen: the same mail, the same webhook, the same retry
        var e = new Event((long)id, at, type, origin, source, Json.Read<JsonElement>(body));
        lock (_gate) foreach (var (p, q) in _subs) if (type.StartsWith(p, StringComparison.Ordinal)) q.Writer.TryWrite(e);
        return e;
    }

    public IDisposable Subscribe(string prefix, Func<Event, Task> handler, int capacity = 256)
    {
        var q = Channel.CreateBounded<Event>(new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        lock (_gate) _subs.Add((prefix, q));
        _ = Task.Run(async () =>
        {
            await foreach (var e in q.Reader.ReadAllAsync())
                try { await handler(e); } catch (Exception x) { Failed?.Invoke(e.Type, x); }
        });
        return new Unsub(() => { lock (_gate) _subs.RemoveAll(s => s.Queue == q); q.Writer.TryComplete(); });
    }

    public List<Event> Recent(string prefix = "", int limit = 50) => db.Query("SELECT * FROM events WHERE type LIKE $like ORDER BY id DESC LIMIT $limit", new { like = prefix + "%", limit },
        r => new Event(r.Int("id"), r.Time("at"), r.Str("type"), r.Enum<Origin>("origin"), r.Str("source"), Json.Read<JsonElement>(r.Str("payload"))));

    /// <summary>Raw activity is only useful briefly; keep consequential history, drop the noise.</summary>
    public int Prune(TimeSpan activity, TimeSpan rest) => db.Exec("DELETE FROM events WHERE (type LIKE 'activity.%' AND at < $a) OR at < $b", new { a = clock.Now - activity, b = clock.Now - rest });

    sealed class Unsub(Action a) : IDisposable { public void Dispose() => a(); }
}

public sealed class Settings(Db db, IClock clock)
{
    public string? Get(string key) => db.Scalar("SELECT value FROM settings WHERE key=$key", new { key }) as string;
    public string Get(string key, string fallback) => Get(key) ?? fallback;
    public bool Flag(string key, bool fallback = false) => Get(key) is { } v ? v is "true" or "1" or "on" : fallback;
    public double Number(string key, double fallback) => double.TryParse(Get(key), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : fallback;
    public TimeOnly Time(string key, string fallback) => TimeOnly.TryParse(Get(key), System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : TimeOnly.Parse(fallback, System.Globalization.CultureInfo.InvariantCulture);
    public Dictionary<string, string> All() => db.Query("SELECT key,value FROM settings ORDER BY key", null, r => (r.Str("key"), r.Str("value"))).ToDictionary(x => x.Item1, x => x.Item2);

    /// <summary>The owner's timezone, or null to use this PC's local time. Empty means PC local time; nothing is forced.</summary>
    public TimeZoneInfo? Zone => Get("owner.timezone") is { Length: > 0 } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : null;
    /// <summary>The same moment in the owner's timezone (or PC local time when none is set).</summary>
    public DateTimeOffset Local(DateTimeOffset t) => Zone is { } z ? TimeZoneInfo.ConvertTime(t, z) : t.ToLocalTime();

    /// <summary>Settings decide what ITACHI may do, so only the owner can change them. Known keys are validated and
    /// normalised here, at write time, so a bad value is refused with a reason instead of silently falling back later.</summary>
    public void Set(string key, string value, Origin by)
    {
        if (by is not Origin.Owner) throw new UnauthorizedAccessException($"Only the owner can change settings (attempted by {by}: {key}).");
        db.Exec("INSERT INTO settings VALUES($key,$value,$now) ON CONFLICT(key) DO UPDATE SET value=$value, updated=$now", new { key, value = Validate(key, value), now = clock.Now });
    }

    static readonly Dictionary<string, string[]> Choices = new()
    {
        ["autonomy"] = ["observer", "balanced", "autonomous"],
        ["discipline"] = ["disabled", "gentle", "contextual", "enforced"],
        ["profile"] = ["eco", "balanced", "performance"],
        ["mind.prefer"] = ["local", "cloud", "gemini", "openai", "anthropic", "openrouter", "groq", "custom"],
        ["mind.size"] = ["small", "medium", "large"],
        ["cloud.provider"] = ["gemini", "openai", "anthropic", "openrouter", "groq", "custom"],
        ["voice.provider"] = ["gemini", "local"],
        ["voice.denoise"] = ["auto", "on", "off"],
        ["eye"] = ["sharingan", "original"],
        ["startup.sequence"] = ["full", "off"],
        ["quiet.mode"] = ["None", "Quiet", "DoNotDisturb", "Recording", "Meeting", "Gaming", "Privacy", "Break"],
    };
    static readonly HashSet<string> Flags = ["cloud.private", "google.drafts", "humour", "mcp", "mind.cloud", "mind.local", "motion.reduced", "mute", "setup.shown", "sheets.sponsorships", "voice.headphones", "voice.silent", "voice.wake", "yield.render"];
    static readonly Dictionary<string, (double Lo, double Hi, bool Whole)> Numbers = new()
    {
        ["cadence.days"] = (1, 30, true), ["cloud.day"] = (1, 100000, true), ["gemini.day"] = (1, 100000, true),
        ["budget.month"] = (0, 1e12, false), ["budget.per_request"] = (0, 1e9, false),
        ["volume.interface"] = (0, 1, false), ["volume.startup"] = (0, 1, false), ["volume.voice"] = (0, 1, false),
        ["voice.speed"] = (0.1, 5, false), ["voice.pause"] = (0, 30, false), ["voice.followup"] = (0, 3600, false),
        ["voice.release"] = (0, 100000, false), ["mind.release"] = (0, 100000, false), ["mind.context"] = (512, 1048576, true),
        ["voice.local.en"] = (0, 10000, true), ["voice.local.hi"] = (0, 10000, true), ["phone.seq"] = (0, 9e15, true),
    };
    static readonly HashSet<string> Times = ["routine.home", "routine.start", "routine.end"];

    /// <summary>
    /// The typed schema for known keys. An empty value always means "unset, use the default". Unknown keys are allowed:
    /// some keys are dynamic (cloud.model.&lt;provider&gt;, workspace.&lt;name&gt;) and internal writes must not break,
    /// so rejecting everything unlisted would be riskier than validating every known key strictly.
    /// </summary>
    public static string Validate(string key, string value)
    {
        var v = value.Trim();
        if (v.Length == 0) return "";
        ArgumentException Bad(string want) => new($"'{value}' is not a valid {key}. It must be {want}. Nothing was saved.");
        if (Choices.TryGetValue(key, out var options))
            return options.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase)) ?? throw Bad("one of: " + string.Join(", ", options));
        if (Flags.Contains(key))
            return v.ToLowerInvariant() switch { "true" or "1" or "on" => "true", "false" or "0" or "off" => "false", _ => throw Bad("true or false") };
        if (Numbers.TryGetValue(key, out var range))
        {
            if (!double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var n) || double.IsNaN(n) || n < range.Lo || n > range.Hi || range.Whole && n != Math.Floor(n))
                throw Bad(range.Whole ? $"a whole number from {range.Lo:0} to {range.Hi:0}" : $"a number from {range.Lo:0.##} to {range.Hi:0.##}");
            return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (Times.Contains(key))
            return TimeOnly.TryParseExact(v, ["HH:mm", "H:mm"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : throw Bad("a time like 15:00");
        switch (key)
        {
            case "owner.timezone":
                return TimeZoneInfo.TryFindSystemTimeZoneById(v, out _) ? v : throw Bad("a timezone name like Asia/Kolkata or Asia/Karachi, or empty for this PC's time");
            case "budget.currency":
                return v.Length == 3 && v.All(char.IsLetter) ? v.ToUpperInvariant() : throw Bad("a three-letter currency code like INR");
            case "cloud.url": case "phone.url":
                return Uri.TryCreate(v, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? v : throw Bad("a full http or https address");
            case "quiet.until":
                return DateTimeOffset.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out _) ? v : throw Bad("a date and time");
            default:
                return value; // known free-text keys (about, city, paths, model names, workspace.*, cloud.model.*) and unknown keys
        }
    }
}
