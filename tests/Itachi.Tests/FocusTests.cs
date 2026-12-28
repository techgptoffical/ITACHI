using Itachi.Control;

namespace Itachi.Tests;

public class FocusTests
{
    [Fact]
    public void Picks_another_process_in_the_same_session_with_a_window()
    {
        var running = new[] { new Focus.Candidate(100, 1, 500), new Focus.Candidate(200, 1, 600) };
        Assert.Equal(new Focus.Candidate(100, 1, 500), Focus.Pick(running, selfId: 999, session: 1));
    }

    [Fact]
    public void Ignores_itself()
    {
        var running = new[] { new Focus.Candidate(100, 1, 500) };
        Assert.Null(Focus.Pick(running, selfId: 100, session: 1));
    }

    [Fact]
    public void Ignores_other_sessions()
    {
        var running = new[] { new Focus.Candidate(100, 2, 500) };
        Assert.Null(Focus.Pick(running, selfId: 999, session: 1));
    }

    [Fact]
    public void Ignores_processes_without_a_window()
    {
        var running = new[] { new Focus.Candidate(100, 1, 0), new Focus.Candidate(200, 1, 600) };
        Assert.Equal(new Focus.Candidate(200, 1, 600), Focus.Pick(running, selfId: 999, session: 1));
    }

    [Fact]
    public void Returns_null_when_nothing_is_running()
    {
        Assert.Null(Focus.Pick(Array.Empty<Focus.Candidate>(), selfId: 999, session: 1));
    }
}
