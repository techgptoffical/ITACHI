using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Itachi.Core.Diagnostics;

/// <summary>
/// Captures bounded, privacy-conscious diagnostic incidents for the future Auto-Heal workflow.
/// It never edits files, launches processes, executes generated code, or changes assistant state.
/// </summary>
public sealed class AutoHealMonitor
{
    private const int MaxRecentIncidents = 100;
    private readonly ConcurrentQueue<AutoHealIncident> _recent = new();

    /// <summary>Records an exception as evidence for diagnosis; callers remain responsible for normal error handling.</summary>
    public AutoHealIncident Record(string operation, Exception exception, string? component = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(exception);

        var type = exception.GetType().FullName ?? exception.GetType().Name;
        var message = Sanitize(exception.Message, 500);
        var stack = Sanitize(exception.StackTrace ?? string.Empty, 2_000);
        var fingerprintInput = $"{type}\n{operation}\n{message}";
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintInput)))
            .ToLowerInvariant()[..16];

        var incident = new AutoHealIncident(
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            Sanitize(operation, 100),
            Sanitize(component ?? "unknown", 80),
            type,
            message,
            stack,
            fingerprint,
            AutoHealStatus.Captured);

        _recent.Enqueue(incident);
        while (_recent.Count > MaxRecentIncidents && _recent.TryDequeue(out _)) { }
        return incident;
    }

    /// <summary>Returns a snapshot of recent incidents, newest first.</summary>
    public IReadOnlyList<AutoHealIncident> Recent(int limit = 20)
    {
        if (limit is < 1 or > MaxRecentIncidents)
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        return _recent.ToArray().Reverse().Take(limit).ToArray();
    }

    private static string Sanitize(string value, int maxLength)
    {
        // Avoid persisting common credential-shaped values and local absolute paths in diagnostic summaries.
        var safe = Regex.Replace(value, @"(?i)(api[_-]?key|token|password|secret)\s*[:=]\s*[^\s;,&]+", "$1=[REDACTED]");
        safe = Regex.Replace(safe, @"(?i)Bearer\s+[A-Za-z0-9._~+/-]+=*", "Bearer [REDACTED]");
        safe = Regex.Replace(safe, @"[A-Za-z]:\\(?:[^\s:]+\\)*[^\s:]*", "[LOCAL_PATH]");
        safe = Regex.Replace(safe, @"/(?:home|Users)/[^\s:]+", "[LOCAL_PATH]");
        return safe.Length <= maxLength ? safe : safe[..maxLength];
    }
}

public enum AutoHealStatus
{
    Captured,
    Diagnosing,
    ProposalReady,
    AwaitingOwnerApproval,
    Testing,
    Resolved,
    Rejected,
    RolledBack
}

/// <summary>Immutable diagnostic evidence. A future repair proposal must be separately reviewed and approved.</summary>
public sealed record AutoHealIncident(
    string Id,
    DateTimeOffset CapturedAt,
    string Operation,
    string Component,
    string ExceptionType,
    string Message,
    string StackTrace,
    string Fingerprint,
    AutoHealStatus Status);
