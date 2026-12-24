using System.Text.Json;
using Itachi.Core;
using Itachi.Core.Guardian;
using Itachi.Core.Mind;
using Itachi.Core.Planning;
using Itachi.Core.Store;
using Itachi.Service;

namespace Itachi.Tests;

/// <summary>The sponsor lifecycle end to end: mail proposes, the owner confirms, money is expected once, received only with proof.</summary>
public class SponsorTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-sponsor-" + Guid.NewGuid().ToString("n"));
    readonly FakeClock _clock; readonly Scripted _mind = new("local"); readonly Kernel k;
    public SponsorTests() { var d = new DateTime(2026, 12, 18, 15, 10, 0); _clock = new(new(d, TimeZoneInfo.Local.GetUtcOffset(d))); k = new(_dir, _clock, _ => [_mind]); }
    public void Dispose() { k.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
    Task<Reply> Ask(string t) => k.Assistant.Ask(t, "cli", false);
    DateTimeOffset At(int day, int hour = 18) { var d = new DateTime(2026, 12, day, hour, 0, 0); return new(d, TimeZoneInfo.Local.GetUtcOffset(d)); }

    [Fact] public async Task Confirm_link_expect_and_received_in_plain_words()
    {
        var deal = k.Work.SaveDeal("Acme", "agreed", ["60 second integration"], At(25), 40000, "INR", Certainty.Proposed, "gmail:m1", _clock.Now);
        Assert.Empty(k.Work.Payments()); // mail alone never creates money owed

        var asked = await Ask("confirm the Acme deal");
        Assert.NotNull(asked.Approval); // a contract waits for approval on the exact terms
        Assert.Equal(Certainty.Proposed, k.Work.Deals()[0].Certainty);
        Assert.Contains("confirmed", (await Ask("approve")).Text);
        Assert.Equal(Certainty.Confirmed, k.Work.Deals()[0].Certainty);
        var pay = Assert.Single(k.Work.Payments()); Assert.Equal(40000, pay.Amount);

        k.Work.StartVideo("GPU test", At(24));
        Assert.Contains("linked", (await Ask("link the Acme deal to GPU test")).Text);
        Assert.NotNull(k.Work.Deals()[0].Project);

        Assert.Contains("Noted", (await Ask("expect 40000 INR from Acme by 10 January")).Text);
        Assert.Single(k.Work.Payments()); // recording it again updates, never duplicates
        Assert.Equal(10, k.Work.Payments()[0].Due!.Value.LocalDateTime.Day);

        var refused = await Ask("Acme paid 40000 INR");
        Assert.Contains("proof", refused.Text); Assert.Single(k.Work.Payments()); // amount alone is not evidence
        Assert.Contains("Marked received", (await Ask("Acme paid 40000 INR, bank mail 12 December")).Text);
        Assert.Empty(k.Work.Payments());
        Assert.Contains("bank mail 12 December", k.Work.Payments(false)[0].Evidence);
        Assert.Contains(k.Work.History(deal.Id), h => h.Note.Contains("confirmed"));
        Assert.Contains(k.Work.History(deal.Id), h => h.Note.Contains("received"));
    }

    [Fact] public void Expected_payment_is_created_once_and_only_for_confirmed_deals()
    {
        using var r = new Rig();
        var proposed = r.Work.SaveDeal("Nimbus", "payment", [], r.At(25, 18), 600, "USD", Certainty.Proposed, "gmail:m9", r.Clock.Now);
        Assert.Empty(r.Work.Payments(false)); // payment-stage mail is still only a proposal
        r.Work.SaveDeal("Nimbus", "payment", [], r.At(25, 18), 600, "USD", Certainty.Proposed, "gmail:m9", r.Clock.Now); // re-sync
        Assert.Single(r.Work.Deals(false)); Assert.Empty(r.Work.Payments(false));

        r.Work.ConfirmDeal(proposed.Id, Origin.Owner);
        Assert.Single(r.Work.Payments());
        r.Work.ConfirmDeal(proposed.Id, Origin.Owner); // repeat
        r.Work.SaveDeal("Nimbus", "payment", [], r.At(25, 18), 600, "USD", Certainty.Proposed, "gmail:m10", r.Clock.Now);
        Assert.Single(r.Work.Payments(false)); // still exactly one, and the confirmed deal was not un-confirmed
        Assert.Equal(Certainty.Confirmed, r.Work.Deals()[0].Certainty);
        // Overdue prediction can now fire from real data.
        r.Clock.Now = r.At(28, 18);
        Assert.Contains(new Predictor(r.Memory).Look(r.Plan(), r.Work.Deals(), r.Work.Payments(), new()), x => x.What.Contains("hasn’t paid"));
    }

    [Fact] public void Two_deals_for_one_brand_coexist_with_history()
    {
        using var r = new Rig();
        var first = r.Work.SaveDeal("Acme", "offer", ["1 video"], r.At(25, 18), 10000, "INR", Certainty.Proposed, "gmail:a", r.Clock.Now);
        var second = r.Work.SaveDeal("Acme", "offer", ["2 videos"], r.At(28, 18), 25000, "INR", Certainty.Proposed, "gmail:b", r.Clock.Now);
        Assert.NotEqual(first.Id, second.Id); Assert.Equal(2, r.Work.Deals().Count);
        // An update to the first (same deadline, new amount) joins it instead of overwriting the second.
        var updated = r.Work.SaveDeal("Acme", "negotiating", ["1 video"], r.At(25, 18), 12000, "INR", Certainty.Proposed, "gmail:c", r.Clock.Now);
        Assert.Equal(first.Id, updated.Id); Assert.Equal(12000, updated.Amount);
        Assert.Equal(25000, r.Work.Deals().First(d => d.Id == second.Id).Amount);
        Assert.True(r.Work.History(first.Id).Count >= 2);
        Assert.All(r.Work.History(first.Id), h => Assert.NotEmpty(h.Source));
    }

    [Fact] public async Task Published_and_analysis_exist_and_cadence_follows_the_schedule()
    {
        var (_, tasks) = k.Work.StartVideo("First video", At(24));
        Assert.Contains(tasks, t => t.Stage == "published" && t.Due == At(24));
        Assert.Contains(tasks, t => t.Stage == "analysis" && t.Due == At(26));
        // A future upload is already planned, so the next slot is after it plus the cadence, not today plus three.
        await Ask("new video: Second video");
        var second = k.Work.All(false).Where(t => t.Stage == "published").Max(t => t.Due!.Value);
        Assert.Equal(27, second.LocalDateTime.Day);
    }

    [Fact] public async Task Owner_cadence_wins_over_the_learned_rhythm()
    {
        var channel = k.Memory.Entity("channel", "Test Channel");
        k.Memory.Learn(channel.Id, "upload rhythm", "one video every 7 days", Certainty.Confirmed, .9, Origin.External, "youtube", _clock.Now.AddDays(30));
        Assert.Equal(7, k.Assistant.Cadence()); // learned rhythm is the default
        k.Work.StartVideo("Planned", At(20));
        k.Settings.Set("cadence.days", "2", Origin.Owner);
        Assert.Equal(2, k.Assistant.Cadence()); // the owner's setting always wins
        await Ask("new video: Next one");
        var next = k.Work.All(false).Where(t => t.Stage == "published").Max(t => t.Due!.Value);
        Assert.Equal(22, next.LocalDateTime.Day);
    }

    [Fact] public void Marking_published_is_idempotent_and_keeps_analysis()
    {
        using var r = new Rig();
        var (video, _) = r.Work.StartVideo("Local agents", r.At(20, 18));
        r.Work.MarkPublished(video.Id, r.At(19, 12));
        r.Work.MarkPublished(video.Id, r.At(19, 12)); // every sync repeats this
        var mine = r.Work.All(false).Where(t => t.Project == video.Id).ToList();
        Assert.Single(mine, t => t.Stage == "published" && t.Status == Status.Done && t.Due == r.At(19, 12));
        Assert.Single(mine, t => t.Stage == "analysis" && t.Due == r.At(21, 12));
        Assert.DoesNotContain(mine, t => t.Stage == "scheduled" && t.Open);
    }

    [Fact] public async Task The_sheet_clears_stale_rows_and_carries_payments()
    {
        using var g = new FakeGoogle();
        k.Secrets.Set("google.client", "cid"); k.Secrets.Set("google.refresh", "rt"); k.Secrets.Set("google.scopes", g.Scopes);
        k.Settings.Set("sheets.sponsorships", "true", Origin.Owner);
        var n = new Connectors(k, g.Url, g.Url);
        var deal = k.Work.SaveDeal("Acme", "active", ["1 video"], At(25), 40000, "INR", Certainty.Confirmed, "owner");
        k.Work.SaveDeal("Nimbus", "offer", [], At(26), 600, "USD", Certainty.Proposed, "gmail:x", _clock.Now);
        await n.SyncAll(true);
        var put = g.Got.Last(x => x.Method == "PUT");
        Assert.Contains("valueInputOption=RAW", put.Path);
        Assert.Contains("Expected amount", put.Body); Assert.Contains("Payment status", put.Body); Assert.Contains("40000", put.Body);
        Assert.Contains(g.Got, x => x.Method == "POST" && x.Path.Contains(":clear") && x.Path.Contains("A4")); // below header + 2 deals
        // The deal count shrinks; the clear range must move up so no stale row survives.
        k.Db.Exec("DELETE FROM deals WHERE id=$id", new { id = deal.Id });
        await n.SyncAll(true);
        Assert.Contains(g.Got, x => x.Method == "POST" && x.Path.Contains(":clear") && x.Path.Contains("A3"));
        Assert.Equal("connected", n.State("sheets"));
    }

    [Fact] public void Gemini_live_is_not_offered_private_tools_unless_trusted()
    {
        Tool T(string name, bool priv = false) => new(name, "", new { }, (_, _) => Task.FromResult(""), Private: priv);
        var tools = new List<Tool> { T("plan_read"), T("memory_search"), T("deal_confirm"), T("payment_received"), T("mail_read", true), T("weather"), T("press") };
        var offered = Tools.Offered(tools, privateAllowed: false).Select(t => t.Name).ToList();
        Assert.Equal(["weather", "press"], offered);
        Assert.Equal(tools.Count, Tools.Offered(tools, privateAllowed: true).Count);
        Assert.True(Tools.IsPrivateName("deal_confirm"));
        Assert.False(Tools.IsPrivateName("weather"));
    }
}
