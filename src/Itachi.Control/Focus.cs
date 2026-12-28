using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Itachi.Control;

/// <summary>Brings an already running Settings window forward when a second launch finds it open.</summary>
public static class Focus
{
    const int SwRestore = 9;

    /// <summary>One running Settings process as seen by the launcher.</summary>
    public readonly record struct Candidate(int Id, int Session, nint Window);

    [DllImport("user32.dll")] static extern bool ShowWindow(nint hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hWnd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hWnd);

    /// <summary>Picks the first other process in the same session that has a main window. Pure: no Win32 calls.</summary>
    public static Candidate? Pick(IEnumerable<Candidate> running, int selfId, int session) =>
        running.Where(c => c.Id != selfId && c.Session == session && c.Window != 0)
               .Cast<Candidate?>().FirstOrDefault();

    /// <summary>Finds the other ItachiSettings window in this session and brings it forward. Returns false if none was found.</summary>
    public static bool RaiseExisting()
    {
        var self = Process.GetCurrentProcess();
        var procs = Process.GetProcessesByName("ItachiSettings");
        try
        {
            var running = procs.Select(p => new Candidate(p.Id, p.SessionId, p.MainWindowHandle)).ToList();
            var pick = Pick(running, self.Id, self.SessionId);
            if (pick is not { } c) return false;
            if (IsIconic(c.Window)) ShowWindow(c.Window, SwRestore);
            SetForegroundWindow(c.Window);
            return true;
        }
        finally
        {
            foreach (var p in procs) p.Dispose();
        }
    }
}
