using Itachi.Core;
using Itachi.Core.Guardian;
using Itachi.Core.Planning;
using Itachi.Core.Store;
using Itachi.Service;

namespace Itachi.Tests;

/// <summary>The enforcement wiring: money, private tools, autonomy and settings are refused or allowed where promised.</summary>
public class EnforcementTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-enf-" + Guid.NewGuid().ToString("n"));
    readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 18, 15, 10, 0, TimeSpan.Zero));
    Kernel k;
    public EnforcementTests() => k = new Kernel(_dir, _clock);
    public void Dispose() { k.Dispose(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
    void Set(string key, string value) => k.Settings.Set(key, value, Origin.Owner);

    [Fact] public void Paid_providers_are_classified_and_free_ones_are_not()
    {
        Assert.True(Spending.Paid("openai", "gpt-x", null)); Assert.True(Spending.Paid("anthropic", "claude-x", null));
        Assert.True(Spending.Paid("openrouter", "some/model", null)); Assert.False(Spending.Paid("openrouter", "some/model:free", null));
        Assert.False(Spending.Paid("custom", "m", "http://127.0.0.1:11434/v1")); Assert.True(Spending.Paid("custom", "m", "https://example.com/v1"));
        Assert.False(Spending.Paid("gemini", "gemini-flash-latest", null)); Assert.False(Spending.Paid("groq", "llama", null));
    }

    [Fact] public void The_budget_gate_refuses_paid_work_it_cannot_cover()
    {
        Assert.Contains("budget.month", Spending.Refusal("openai", "m", null, budget: 0, estimate: 1, _ => true));
        Assert.Null(Spending.Refusal("openai", "m", null, budget: 100, estimate: 1, _ => true));
        Assert.Contains("monthly budget", Spending.Refusal("openai", "m", null, budget: 5, estimate: 1, _ => false));
        Assert.Null(Spending.Refusal("openrouter", "x:free", null, budget: 0, estimate: 1, _ => false));
        Assert.Null(Spending.Refusal("custom", "m", "http://localhost:1234/v1", budget: 0, estimate: 1, _ => false));
        Assert.NotNull(Spending.Refusal("custom", "m", "https://example.com/v1", budget: 0, estimate: 1, _ => true));
        Assert.Null(Spending.Refusal("gemini", "m", null, budget: 0, estimate: 1, _ => false));
    }

    [Fact] public async Task A_paid_provider_is_unavailable_at_a_zero_budget_and_available_with_one()
    {
        Set("mind.cloud", "true"); Set("cloud.provider", "openai"); Set("cloud.model.openai", "m"); k.Secrets.Set("ai.openai", "x");
        Assert.False(k.Cloud.Available);
        var no = await Assert.ThrowsAsync<InvalidOperationException>(() => k.Cloud.Try("openai", default)); Assert.Contains("budget.month", no.Message);
        Set("budget.month", "100"); Assert.True(k.Cloud.Available);
        Set("budget.month", "0"); Set("cloud.provider", "openrouter"); Set("cloud.model.openrouter", "x:free"); k.Secrets.Set("ai.openrouter", "x");
        Assert.True(k.Cloud.Available); // a ':free' model costs nothing
        Set("cloud.model.openrouter", "x"); Assert.False(k.Cloud.Available);
    }

    [Fact] public async Task Private_tools_are_never_offered_to_or_run_for_a_non_private_mind()
    {
        var cloud = new Scripted("cloud", false).Use("plan_read", new { }).Say("I can't see that.");
        var local = new Scripted("local").Use("plan_read", new { }).Say("Your plan.");
        k.Dispose(); k = new Kernel(_dir, _clock, _ => new IMind[] { local, cloud }); Set("mind.prefer", "cloud");
        var ran = 0;
        var tools = new List<Tool>
        {
            new("plan_read", "Read the plan", new { type = "object" }, (_, _) => { ran++; return Task.FromResult("SECRET PLAN"); }),
            new("web_read", "Read a page", new { type = "object" }, (_, _) => Task.FromResult("public")),
        };
        var r = await k.Cortex.Think("s", [("user", "what is my plan")], tools, false, false, null, default);
        Assert.Equal("I can't see that.", r.Text); Assert.Equal(0, ran);
        Assert.DoesNotContain("plan_read", cloud.Offered); Assert.Contains("web_read", cloud.Offered);
        Assert.All(cloud.Saw, s => Assert.DoesNotContain("SECRET PLAN", s));
        Set("mind.prefer", "local");
        Assert.Equal("Your plan.", (await k.Cortex.Think("s", [("user", "what is my plan")], tools, false, false, null, default)).Text);
        Assert.Equal(1, ran); Assert.Contains("plan_read", local.Offered);
    }

    Decision D(string cap, Origin origin = Origin.Model, bool named = false, bool tainted = false) =>
        k.Guardian.Evaluate(new(cap, new { app = "Google Chrome", host = "example.com", workflow = "film time" }, origin, "test", "Do it", tainted, named));

    [Fact] public void Observer_asks_before_anything_that_changes_something_even_for_the_owner()
    {
        Set("autonomy", "observer");
        Assert.Equal(Verdict.Allow, D("task.read", Origin.Owner).Verdict);
        Assert.Equal(Verdict.Ask, D("app.launch", Origin.Owner).Verdict);
        Assert.Equal(Verdict.Ask, D("input.act", Origin.Model, named: true).Verdict);
        k.Guardian.SetGrant("input.act", "google chrome", "always", Origin.Owner);
        Assert.Equal(Verdict.Ask, D("input.act", Origin.Model, named: true).Verdict); // a standing grant does not make Observer act
    }

    [Fact] public void Balanced_asks_before_pressing_and_autonomous_does_it_in_the_owners_words()
    {
        Set("autonomy", "balanced");
        Assert.Equal(Verdict.Allow, D("view.scroll").Verdict); // reversible
        Assert.Equal(Verdict.Ask, D("input.act", named: true).Verdict);
        Assert.Equal(Verdict.Ask, D("window.close", named: true).Verdict);
        Assert.Equal(Verdict.Ask, D("tab.close", named: true).Verdict);
        Assert.Equal(Verdict.Ask, D("workflow.run").Verdict); // consequential, no grant
        k.Guardian.SetGrant("input.act", "google chrome", "always", Origin.Owner);
        Assert.Equal(Verdict.Allow, D("input.act", named: true).Verdict); // a standing grant covers it in Balanced
        Assert.Equal(Verdict.Ask, D("input.act", named: true, tainted: true).Verdict); // but never tainted work
        Set("autonomy", "autonomous");
        Assert.Equal(Verdict.Allow, D("window.close", named: true).Verdict);
        Assert.Equal(Verdict.Allow, D("tab.close", named: true).Verdict);
        Assert.Equal(Verdict.Ask, D("window.close").Verdict); // not in the owner's words
        Assert.Equal(Verdict.Ask, D("workflow.run", tainted: true).Verdict);
        Assert.Equal(Verdict.Deny, D("app.launch", Origin.External).Verdict);
    }

    [Fact] public void Invalid_settings_are_refused_at_write_time_with_a_reason()
    {
        foreach (var (key, value) in new[] { ("autonomy", "high"), ("discipline", "harsh"), ("profile", "turbo"), ("mind.prefer", "moon"), ("cloud.provider", "skynet"), ("cadence.days", "0"), ("cadence.days", "31"), ("cadence.days", "soon"), ("budget.month", "-5"), ("budget.per_request", "-1"), ("cloud.day", "0"), ("gemini.day", "many"), ("routine.start", "25:99"), ("routine.home", "lunch"), ("owner.timezone", "Mars/Olympus"), ("cloud.private", "maybe"), ("budget.currency", "rupees") })
        {
            var e = Assert.Throws<ArgumentException>(() => Set(key, value)); Assert.Contains(key, e.Message);
        }
        Assert.Null(k.Settings.Get("autonomy")); // nothing was saved
    }

    [Fact] public void Valid_settings_are_accepted_and_normalised()
    {
        Set("autonomy", "Balanced"); Assert.Equal("balanced", k.Settings.Get("autonomy"));
        Set("cadence.days", "3"); Set("budget.month", "500"); Set("budget.per_request", "2.5"); Set("budget.currency", "inr");
        Assert.Equal("INR", k.Settings.Get("budget.currency"));
        Set("routine.start", "9:05"); Assert.Equal("09:05", k.Settings.Get("routine.start"));
        Set("cloud.private", "1"); Assert.Equal("true", k.Settings.Get("cloud.private")); Assert.True(k.Settings.Flag("cloud.private"));
        Set("owner.timezone", "Asia/Karachi"); Assert.Equal("Asia/Karachi", k.Settings.Get("owner.timezone"));
        Set("owner.timezone", ""); Assert.Null(k.Settings.Zone); // empty means this PC's time
        Set("some.future.key", "anything"); Assert.Equal("anything", k.Settings.Get("some.future.key")); // unknown keys are allowed, by design
        Set("cloud.model.openai", "gpt-x"); Set("workspace.recording", "OBS, Premiere");
    }

    [Fact] public void Routine_hours_are_read_in_the_owners_timezone()
    {
        Set("routine.home", "13:00"); Set("routine.start", "15:00"); Set("routine.end", "21:00");
        var at = new DateTimeOffset(2026, 12, 18, 7, 45, 0, TimeSpan.Zero); // 12:45 in Karachi, 13:15 in Kolkata
        Set("owner.timezone", "Asia/Karachi"); Assert.False(Routine.From(k.Settings).Personal(at));
        Set("owner.timezone", "Asia/Kolkata"); Assert.True(Routine.From(k.Settings).Personal(at));
        Assert.True(Routine.From(k.Settings).Working(at.AddHours(2))); // 15:15 in Kolkata
    }
}
