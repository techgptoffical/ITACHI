using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Itachi.Core.Skills;

/// <summary>
/// Validates skill packages and records the review decision before any future runtime can activate them.
/// This class deliberately does not load assemblies, execute scripts, or grant permissions.
/// </summary>
public static partial class SkillForge
{
    private static readonly HashSet<string> KnownPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "read.files", "write.files", "read.screen", "control.input",
        "network.http", "microphone", "camera", "system.launch"
    };

    private static readonly HashSet<string> AlwaysReviewPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "write.files", "control.input", "network.http", "microphone",
        "camera", "system.launch"
    };

    public static SkillPackageReview Review(string manifestJson, string packageRoot, bool ownerApproved)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageRoot);

        SkillManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<SkillManifest>(manifestJson,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException ex)
        {
            return SkillPackageReview.Rejected($"Invalid manifest JSON: {ex.Message}");
        }

        if (manifest is null)
            return SkillPackageReview.Rejected("Manifest is empty.");

        if (!Slug().IsMatch(manifest.Id ?? ""))
            return SkillPackageReview.Rejected("Skill id must contain only lowercase letters, digits, and hyphens.");

        if (string.IsNullOrWhiteSpace(manifest.Name) || manifest.Name.Length > 80)
            return SkillPackageReview.Rejected("Skill name is required and must be 80 characters or fewer.");

        if (!Version().IsMatch(manifest.Version ?? ""))
            return SkillPackageReview.Rejected("Version must use semantic version format, for example 1.2.3.");

        if (string.IsNullOrWhiteSpace(manifest.EntryPoint))
            return SkillPackageReview.Rejected("An entry point is required.");

        var root = Path.GetFullPath(packageRoot);
        var entry = Path.GetFullPath(Path.Combine(root, manifest.EntryPoint));
        var relative = Path.GetRelativePath(root, entry);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return SkillPackageReview.Rejected("Entry point must stay inside the skill package.");

        if (!File.Exists(entry))
            return SkillPackageReview.Rejected("The declared entry-point file does not exist.");

        var requested = (manifest.Permissions ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var unknown = requested.Where(p => !KnownPermissions.Contains(p)).ToArray();
        if (unknown.Length > 0)
            return SkillPackageReview.Rejected($"Unknown permissions: {string.Join(", ", unknown)}.");

        var needsApproval = requested.Any(AlwaysReviewPermissions.Contains);
        if (needsApproval && !ownerApproved)
            return new SkillPackageReview(
                SkillReviewState.AwaitingOwnerApproval,
                manifest,
                requested,
                "This skill requests access that needs explicit owner approval. It has not been activated.",
                null);

        return new SkillPackageReview(
            SkillReviewState.ReadyForSandboxTests,
            manifest,
            requested,
            "Manifest and permissions passed static review. Run isolated tests before activation.",
            null);
    }

    /// <summary>Computes a package-file hash for audit records; it does not execute or trust the file.</summary>
    public static async Task<string> Sha256Async(string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Slug();

    [GeneratedRegex("^(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)\\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Version();
}

public sealed record SkillManifest(
    string Id,
    string Name,
    string Version,
    string EntryPoint,
    string[]? Permissions = null,
    string? Description = null);

public enum SkillReviewState
{
    Rejected,
    AwaitingOwnerApproval,
    ReadyForSandboxTests
}

public sealed record SkillPackageReview(
    SkillReviewState State,
    SkillManifest? Manifest,
    IReadOnlyList<string> Permissions,
    string Message,
    string? Error)
{
    public bool MayEnterSandbox => State == SkillReviewState.ReadyForSandboxTests;

    public static SkillPackageReview Rejected(string error) =>
        new(SkillReviewState.Rejected, null, [], error, error);
}
