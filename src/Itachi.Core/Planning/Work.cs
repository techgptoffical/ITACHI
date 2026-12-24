using Itachi.Core.Store;

namespace Itachi.Core.Planning;

public enum Status { Todo, Doing, Waiting, Done, Dropped }
public enum Actor { Owner, Itachi, Other }

public sealed record WorkTask(string Id, string Title, string? Project, string Stage, Status Status, int Estimate, int? Actual, DateTimeOffset? Due, bool Hard, int Weight, Actor Actor,
    Certainty Certainty, string Source, DateTimeOffset Created, DateTimeOffset Updated, DateTimeOffset? Started, DateTimeOffset? Done, string? WaitingOn)
{
    public bool Open => Status is Status.Todo or Status.Doing or Status.Waiting;
}
public sealed record Deal(string Id, string Brand, string? Project, string Status, string[] Deliverables, DateTimeOffset? Deadline, double? Amount, string? Currency, Certainty Certainty, string Source, DateTimeOffset Updated, DateTimeOffset? LastInbound, DateTimeOffset? LastOutbound);
public sealed record Payment(string Id, string Deal, string Status, double Amount, string Currency, DateTimeOffset? Due, string? Evidence);
public sealed record DealHistory(long Id, string Deal, DateTimeOffset At, string Status, Certainty Certainty, double? Amount, string? Currency, string Source, string Note);

/// <summary>The content pipeline. Default minutes are only a first guess; they give way to the owner's measured times.</summary>
public static class Pipeline
{
    public static readonly (string Stage, string Verb, int Minutes, Actor Actor)[] Stages =
    [
        ("idea", "Settle the idea for", 20, Actor.Owner), ("research", "Research", 60, Actor.Owner), ("script", "Write the script for", 90, Actor.Owner), ("recording", "Record", 90, Actor.Owner),
        ("editing", "Edit", 180, Actor.Owner), ("thumbnail", "Make the thumbnail for", 45, Actor.Owner), ("seo", "Prepare title and description for", 20, Actor.Itachi), ("approval", "Get approval on", 15, Actor.Other),
        ("scheduled", "Schedule", 10, Actor.Owner), ("published", "Publish", 5, Actor.Owner), ("analysis", "Review performance of", 20, Actor.Itachi),
    ];
    public static int Default(string stage) => Stages.FirstOrDefault(s => s.Stage == stage) is { Stage: not null } s ? s.Minutes : 45;
}

public sealed class Work(Db db, EventLog events, Memory memory, IClock clock)
{
    static WorkTask Map(Row r) => new(r.Str("id"), r.Str("title"), r.StrN("project"), r.Str("stage"), r.Enum<Status>("status"), (int)r.Int("estimate"), r.IntN("actual"), r.TimeN("due"), r.Bool("hard"), (int)r.Int("weight"),
        r.Enum<Actor>("actor"), r.Enum<Certainty>("certainty"), r.Str("source"), r.Time("created"), r.Time("updated"), r.TimeN("started"), r.TimeN("done"), r.StrN("waiting_on"));

    public List<WorkTask> All(bool open = true) => db.Query($"SELECT * FROM tasks {(open ? "WHERE status IN ('todo','doing','waiting')" : "")} ORDER BY due IS NULL, due, created", null, Map);
    public WorkTask? Get(string id) => db.Query("SELECT * FROM tasks WHERE id=$id", new { id }, Map).FirstOrDefault();
    public List<(string Task, string Needs)> Deps() => db.Query("SELECT task,needs FROM deps", null, r => (r.Str("task"), r.Str("needs")));

    public WorkTask? Find(string words)
    {
        var want = Memory.Norm(words).Split(' ').Where(w => w.Length > 2).ToHashSet();
        if (want.Count == 0) return null;
        var scored = All().Select(t => (t, s: Memory.Norm(t.Title + " " + memory.ById(t.Project)?.Name).Split(' ').ToHashSet().Count(want.Contains))).Where(x => x.s > 0).OrderByDescending(x => x.s).ToList();
        // Only act on an unambiguous reference.
        return scored.Count == 0 || scored.Count > 1 && scored[0].s == scored[1].s ? null : scored[0].t;
    }

    public WorkTask Add(string title, string stage = "general", string? project = null, int? minutes = null, DateTimeOffset? due = null, bool hard = false, int weight = 2, Actor actor = Actor.Owner,
        Certainty certainty = Certainty.Confirmed, string source = "owner", string? waitingOn = null, params string[] needs)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A task needs a title.");
        var now = clock.Now;
        var t = new WorkTask(Ids.New("tsk"), title.Trim(), project, stage, waitingOn != null ? Status.Waiting : Status.Todo, minutes ?? Expected(stage), null, due, hard, Math.Clamp(weight, 1, 5), actor, certainty, source, now, now, null, null, waitingOn);
        db.Tx(() =>
        {
            db.Exec("INSERT INTO tasks VALUES($Id,$Title,$Project,$Stage,$Status,$Estimate,$Actual,$Due,$Hard,$Weight,$Actor,$Certainty,$Source,$Created,$Updated,$Started,$Done,$WaitingOn)", t);
            foreach (var n in needs) Need(t.Id, n);
        });
        events.Publish("task.added", new { t.Id, t.Title, t.Due }, Origin.System, source);
        return t;
    }

    public void Need(string task, string needs)
    {
        if (task == needs || Reaches(needs, task)) throw new InvalidOperationException("That would make the tasks wait on each other forever.");
        db.Exec("INSERT INTO deps VALUES($task,$needs) ON CONFLICT DO NOTHING", new { task, needs });
    }

    bool Reaches(string from, string to) => db.Scalar("WITH RECURSIVE w(id) AS (SELECT $from UNION SELECT d.needs FROM deps d JOIN w ON d.task=w.id) SELECT 1 FROM w WHERE id=$to LIMIT 1", new { from, to }) != null;

    public WorkTask Set(string id, Status status, int? actual = null, string? waitingOn = null)
    {
        var t = Get(id) ?? throw new KeyNotFoundException("No such task.");
        var now = clock.Now;
        // Only trust a measured duration when the task was actually started and finished in one plausible sitting.
        var measured = actual ?? (status == Status.Done && t.Started is { } s && (now - s).TotalMinutes is > 2 and < 600 ? (int)(now - s).TotalMinutes : null);
        db.Exec("UPDATE tasks SET status=$status, updated=$now, started=CASE WHEN $status='doing' THEN COALESCE(started,$now) ELSE started END, done=CASE WHEN $status='done' THEN $now ELSE NULL END, actual=COALESCE($measured,actual), waiting_on=$waitingOn WHERE id=$id",
            new { id, status, now, measured, waitingOn });
        events.Publish("task." + status.ToString().ToLowerInvariant(), new { id, t.Title }, Origin.System, "work");
        return Get(id)!;
    }

    public void Move(string id, DateTimeOffset? due) { db.Exec("UPDATE tasks SET due=$due, updated=$now WHERE id=$id", new { id, due, now = clock.Now }); events.Publish("task.moved", new { id, due }, Origin.System, "work"); }
    public void Estimate(string id, int minutes) => db.Exec("UPDATE tasks SET estimate=$minutes, updated=$now WHERE id=$id", new { id, minutes, now = clock.Now });

    /// <summary>Learned duration: the owner's median for this kind of work, blended with the default until there is enough evidence.</summary>
    public int Expected(string stage)
    {
        var past = db.Query("SELECT actual FROM tasks WHERE stage=$stage AND status='done' AND actual IS NOT NULL ORDER BY done DESC LIMIT 12", new { stage }, r => (double)r.Int("actual"));
        var prior = Pipeline.Default(stage);
        if (past.Count == 0) return prior;
        past.Sort();
        var median = past.Count % 2 == 1 ? past[past.Count / 2] : (past[past.Count / 2 - 1] + past[past.Count / 2]) / 2;
        var trust = past.Count / (past.Count + 2.0);
        return (int)Math.Round(trust * median + (1 - trust) * prior);
    }

    /// <summary>Creates a whole production chain for a video, each stage waiting on the one before.</summary>
    public (Entity Video, List<WorkTask> Tasks) StartVideo(string title, DateTimeOffset? upload, bool sponsored = false, string from = "script", string source = "owner", Certainty certainty = Certainty.Confirmed)
    {
        var video = memory.Entity("video", title);
        var made = new List<WorkTask>();
        db.Tx(() =>
        {
            string? script = null, edit = null, approval = null, scheduled = null, published = null;
            var first = Array.FindIndex(Pipeline.Stages, s => s.Stage == from);
            foreach (var (stage, verb, _, actor) in Pipeline.Stages.Skip(Math.Max(0, first)))
            {
                if (stage == "approval" && !sponsored) continue;
                string[] needs = stage switch
                {
                    "thumbnail" or "seo" => script != null ? [script] : [], // these can run beside the edit
                    "approval" => [edit!],
                    "scheduled" => [.. made.Where(m => m.Stage is "thumbnail" or "seo").Select(m => m.Id).Append(approval ?? edit).OfType<string>()],
                    "published" => [.. new[] { scheduled ?? approval ?? edit ?? made.LastOrDefault()?.Id }.OfType<string>()],
                    "analysis" => [.. new[] { published }.OfType<string>()],
                    _ => made.Count > 0 ? [made[^1].Id] : [],
                };
                // Published is due on the upload date; performance is reviewed two days later, once there is something to see.
                var due = stage is "scheduled" or "published" ? upload : stage == "analysis" ? upload?.AddDays(2) : null;
                var t = Add($"{verb} “{title}”", stage, video.Id, due: due, hard: sponsored && stage is "scheduled" or "published", weight: sponsored ? 4 : 3, actor: actor, certainty: certainty, source: source, needs: needs);
                made.Add(t);
                if (stage == "script") script = t.Id; else if (stage == "editing") edit = t.Id; else if (stage == "approval") approval = t.Id; else if (stage == "scheduled") scheduled = t.Id; else if (stage == "published") published = t.Id;
            }
        });
        return (video, made);
    }

    static Deal MapDeal(Row r) => new(r.Str("id"), r.Str("brand"), r.StrN("project"), r.Str("status"), Json.Read<string[]>(r.Str("deliverables")), r.TimeN("deadline"), r.NumN("amount"), r.StrN("currency"), r.Enum<Certainty>("certainty"), r.Str("source"), r.Time("updated"), r.TimeN("last_inbound"), r.TimeN("last_outbound"));
    public List<Deal> Deals(bool active = true) => db.Query($"SELECT * FROM deals {(active ? "WHERE status NOT IN ('closed','declined')" : "")} ORDER BY deadline IS NULL, deadline", null, MapDeal);

    void Note(Deal d, string source, string note) =>
        db.Exec("INSERT INTO deal_history(deal,at,status,certainty,amount,currency,source,note) VALUES($Id,$now,$Status,$Certainty,$Amount,$Currency,$source,$note)",
            new { d.Id, now = clock.Now, d.Status, d.Certainty, d.Amount, d.Currency, source, note });
    public List<DealHistory> History(string deal) => db.Query("SELECT * FROM deal_history WHERE deal=$deal ORDER BY at, id", new { deal },
        r => new DealHistory(r.Int("id"), r.Str("deal"), r.Time("at"), r.Str("status"), r.Enum<Certainty>("certainty"), r.NumN("amount"), r.StrN("currency"), r.Str("source"), r.Str("note")));
    Deal ById(string id) => db.Query("SELECT * FROM deals WHERE id=$id", new { id }, MapDeal).FirstOrDefault() ?? throw new KeyNotFoundException("No such sponsorship.");

    /// <summary>
    /// Records what a message or the owner says about a sponsorship. Mail stays "proposed" until the owner confirms it.
    /// A brand may have several deals at once: an update joins an existing deal only when it plainly is that deal
    /// (same source message, or a matching deadline or amount, or the brand's only deal with nothing contradicting it).
    /// A different amount on a different deadline is a different deal, never an overwrite.
    /// </summary>
    public Deal SaveDeal(string brand, string status, string[] deliverables, DateTimeOffset? deadline, double? amount, string? currency, Certainty certainty, string source, DateTimeOffset? inbound = null)
    {
        var b = memory.Entity("sponsor", brand); var now = clock.Now;
        var mine = Deals(false).Where(d => d.Brand == b.Id && d.Status is not ("closed" or "declined")).ToList();
        bool SameDay(Deal d) => d.Deadline is { } x && deadline is { } y && Math.Abs((x - y).TotalHours) <= 12;
        bool SameSum(Deal d) => d.Amount is { } x && amount is { } y && Math.Abs(x - y) < .01 && (currency == null || d.Currency == null || d.Currency == currency);
        bool Clashes(Deal d) => d.Amount is { } x && amount is { } y && Math.Abs(x - y) >= .01 && d.Deadline is { } u && deadline is { } v && Math.Abs((u - v).TotalHours) > 12;
        var cur = mine.FirstOrDefault(d => d.Source == source && source.StartsWith("gmail:"))
            ?? mine.FirstOrDefault(d => SameDay(d) && SameSum(d)) ?? mine.FirstOrDefault(SameDay) ?? mine.FirstOrDefault(SameSum)
            ?? (mine.Count == 1 && !Clashes(mine[0]) ? mine[0] : null);
        Deal saved;
        if (cur == null)
        {
            var id = Ids.New("dea");
            db.Exec("INSERT INTO deals VALUES($id,$brand,NULL,$status,$dl,$deadline,$amount,$currency,$certainty,$source,$now,$now,$inbound,NULL)", new { id, brand = b.Id, status, dl = Json.Write(deliverables), deadline, amount, currency, certainty, source, now, inbound });
            saved = ById(id); Note(saved, source, "recorded");
        }
        else
        {
            if (cur.Deadline is { } was && deadline is { } want && Math.Abs((was - want).TotalHours) > 12)
                events.Publish("deal.deadline-changed", new { cur.Id, brand = b.Name, was, now = want, source }, Origin.External, source);
            // A confirmed deal is never silently un-confirmed by mail, except that a moved deadline needs checking again.
            var sure = certainty == Certainty.Confirmed ? Certainty.Confirmed
                : cur.Certainty == Certainty.Confirmed && deadline is { } nd && cur.Deadline is { } od && Math.Abs((nd - od).TotalHours) > 12 ? Certainty.Proposed : cur.Certainty;
            db.Exec("UPDATE deals SET status=$status, deliverables=CASE WHEN $dl='[]' THEN deliverables ELSE $dl END, deadline=COALESCE($deadline,deadline), amount=COALESCE($amount,amount), currency=COALESCE($currency,currency), certainty=$sure, source=$source, updated=$now, last_inbound=COALESCE($inbound,last_inbound) WHERE id=$id",
                new { id = cur.Id, status, dl = Json.Write(deliverables), deadline, amount, currency, sure, source, now, inbound });
            saved = ById(cur.Id);
            if (saved.Status != cur.Status || saved.Certainty != cur.Certainty || saved.Amount != cur.Amount || saved.Currency != cur.Currency || saved.Deadline != cur.Deadline)
                Note(saved, source, "updated");
        }
        EnsureExpected(saved);
        return saved;
    }

    /// <summary>
    /// A confirmed deal at an agreed stage with a known amount is money owed: one expected payment, created once.
    /// Proposed (mail-derived) deals never create one. The due date defaults to the deal deadline until the owner
    /// records the real payment date, so an unpaid deal still surfaces as overdue instead of vanishing.
    /// </summary>
    Payment? EnsureExpected(Deal d)
    {
        if (d.Certainty != Certainty.Confirmed || d.Status is not ("agreed" or "active" or "approved" or "payment") || d.Amount is not > 0 || string.IsNullOrWhiteSpace(d.Currency)) return null;
        return Payments(false).FirstOrDefault(p => p.Deal == d.Id) ?? Expect(d.Id, d.Amount.Value, d.Currency, d.Deadline);
    }

    public Deal LinkDeal(string deal, string video)
    {
        var d = ById(deal); var v = memory.ById(video) ?? throw new KeyNotFoundException("No such video project.");
        db.Exec("UPDATE deals SET project=$video, updated=$now WHERE id=$deal", new { deal, video, now = clock.Now });
        memory.Link(d.Brand, "sponsors", video); var saved = ById(deal); Note(saved, "owner", $"linked to “{v.Name}”"); return saved;
    }
    public void Replied(string deal) => db.Exec("UPDATE deals SET last_outbound=$now WHERE id=$deal", new { deal, now = clock.Now });

    /// <summary>Only the owner confirms a sponsorship. Confirming also creates the expected payment, once.</summary>
    public Deal ConfirmDeal(string deal, Origin by)
    {
        if (by != Origin.Owner) throw new UnauthorizedAccessException("Only the owner can confirm a sponsorship.");
        var d = ById(deal); var status = d.Status is "approved" or "payment" or "revision" ? d.Status : "active";
        db.Exec("UPDATE deals SET certainty='confirmed', status=$status, updated=$now WHERE id=$deal", new { deal, status, now = clock.Now });
        var saved = ById(deal); Note(saved, "owner", "confirmed by the owner"); EnsureExpected(saved); return saved;
    }

    /// <summary>
    /// One open expected payment per deal: recording it again updates the terms instead of duplicating it,
    /// so re-syncs and repeats are safe. A received payment is never reopened by this.
    /// </summary>
    public Payment Expect(string deal, double amount, string currency, DateTimeOffset? due, string status = "expected")
    {
        _ = ById(deal);
        if (amount <= 0) throw new ArgumentException("An expected payment needs an amount above zero.");
        if (currency is not { Length: 3 }) throw new ArgumentException("An expected payment needs a three-letter currency, such as INR or USD.");
        currency = currency.ToUpperInvariant();
        var open = Payments().FirstOrDefault(p => p.Deal == deal);
        if (open != null)
        {
            db.Exec("UPDATE payments SET amount=$amount, currency=$currency, due=COALESCE($due,due), status=$status, updated=$now WHERE id=$id", new { id = open.Id, amount, currency, due, status, now = clock.Now });
            return Payments(false).First(p => p.Id == open.Id);
        }
        var p = new Payment(Ids.New("pay"), deal, status, amount, currency, due, null);
        db.Exec("INSERT INTO payments VALUES($Id,$Deal,$Status,$Amount,$Currency,$Due,NULL,$now,$now)", new { p.Id, p.Deal, p.Status, p.Amount, p.Currency, p.Due, now = clock.Now });
        Note(ById(deal), "owner", $"expected {amount} {currency}");
        return p;
    }

    /// <summary>Received only with evidence. The database itself refuses "received" without it, and so does this.</summary>
    public Payment Received(string payment, string evidence)
    {
        if (string.IsNullOrWhiteSpace(evidence)) throw new ArgumentException("I only mark a payment received with proof. Tell me the evidence, such as the bank mail or statement line.");
        var p = Payments(false).FirstOrDefault(x => x.Id == payment) ?? throw new KeyNotFoundException("No such payment.");
        db.Exec("UPDATE payments SET status='received', evidence=$evidence, updated=$now WHERE id=$payment", new { payment, evidence = evidence.Trim(), now = clock.Now });
        Note(ById(p.Deal), "owner", $"payment received: {evidence.Trim()}");
        return Payments(false).First(x => x.Id == payment);
    }
    public List<Payment> Payments(bool open = true) => db.Query($"SELECT * FROM payments {(open ? "WHERE status<>'received'" : "")} ORDER BY due", null, r => new Payment(r.Str("id"), r.Str("deal"), r.Str("status"), r.Num("amount"), r.Str("currency"), r.TimeN("due"), r.StrN("evidence")));

    /// <summary>
    /// Seeing the video live is the proof it was published: finish the scheduled and published tasks, record the real
    /// publish date, and make sure the analysis task exists two days later. Safe to run on every sync.
    /// </summary>
    public void MarkPublished(string project, DateTimeOffset at)
    {
        var mine = All(false).Where(t => t.Project == project && t.Status != Status.Dropped).ToList();
        foreach (var t in mine.Where(t => t.Stage == "scheduled" && t.Open)) Set(t.Id, Status.Done);
        var pub = mine.FirstOrDefault(t => t.Stage == "published");
        if (pub == null)
        {
            var name = memory.ById(project)?.Name ?? "the video";
            pub = Add($"Publish “{name}”", "published", project, due: at, actor: Actor.Owner, certainty: Certainty.Confirmed, source: "youtube");
        }
        else if (pub.Due != at) Move(pub.Id, at);
        if (pub.Open) Set(pub.Id, Status.Done);
        var analysis = mine.FirstOrDefault(t => t.Stage == "analysis");
        if (analysis is { Open: true } && analysis.Due != at.AddDays(2)) Move(analysis.Id, at.AddDays(2));
        if (analysis == null)
        {
            var name = memory.ById(project)?.Name ?? "the video";
            Add($"Review performance of “{name}”", "analysis", project, due: at.AddDays(2), actor: Actor.Itachi, certainty: Certainty.Confirmed, source: "youtube", needs: pub.Id);
        }
    }
}
