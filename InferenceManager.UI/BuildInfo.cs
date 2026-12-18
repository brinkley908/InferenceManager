using System.Reflection;

namespace InferenceManager.UI;

/// <summary>
/// Exposes the build identification embedded at compile time through
/// assembly metadata (see InferenceManager.UI.csproj). Values originate
/// exclusively from the build/publish workflow: the explicit build
/// identifier passed via -p:BuildId and best-effort Git metadata resolved
/// at compile time. Nothing is derived from application startup time,
/// executable modification time or the target system clock, and missing
/// metadata yields an explicit fallback rather than invented values.
///
/// The sidebar footer is presented as one labelled line per piece of
/// identification (version / build / commit) so each value is shown in
/// full without clipping: the version line carries only the semantic
/// application version (the SDK-generated "+source revision" suffix is
/// not repeated), the build line carries the complete embedded build
/// identifier, and the commit line carries the short Git SHA with its
/// dirty indicator.
/// </summary>
public static class BuildInfo
{
    private const string BuildIdKey = "BuildId";
    private const string SourceCommitKey = "SourceCommit";
    private const string SourceDirtyKey = "SourceDirty";

    private static readonly Assembly MetadataAssembly = typeof(BuildInfo).Assembly;

    /// <summary>
    /// Application version taken from the assembly informational version,
    /// i.e. the project's existing versioning scheme. This raw value may
    /// carry an SDK-generated "+source revision" suffix; the footer
    /// presentation (<see cref="VersionText"/>) shows only the semantic
    /// version so the Git hash is not repeated.
    /// </summary>
    public static string ApplicationVersion { get; } =
        MetadataAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? MetadataAssembly.GetName().Version?.ToString()
        ?? "unknown";

    /// <summary>
    /// Unique build identifier supplied by the publish workflow, or null
    /// for ordinary development builds where none was provided.
    /// </summary>
    public static string? BuildIdentifier => GetMetadata(BuildIdKey);

    /// <summary>Short Git commit SHA, or null when Git metadata was unavailable.</summary>
    public static string? SourceCommit => GetMetadata(SourceCommitKey);

    /// <summary>True when the working tree was dirty at compile time.</summary>
    public static bool SourceTreeIsDirty => GetMetadata(SourceDirtyKey) == "true";

    /// <summary>First sidebar footer line: the semantic application version.</summary>
    public static string VersionText => FormatVersionLine(ApplicationVersion);

    /// <summary>
    /// Second sidebar footer line: the complete embedded build identifier,
    /// or the explicit development-build fallback when none was supplied.
    /// </summary>
    public static string BuildText => FormatBuildLine(BuildIdentifier);

    /// <summary>
    /// Third sidebar footer line: the short Git SHA with the dirty
    /// indicator where applicable, or null when Git metadata was
    /// unavailable at compile time.
    /// </summary>
    public static string? CommitText => FormatCommitLine(SourceCommit, SourceTreeIsDirty);

    /// <summary>The sidebar footer, one labelled identification line per row.</summary>
    public static string FooterText => string.Join(
        "\n",
        FormatFooterLines(ApplicationVersion, BuildIdentifier, SourceCommit, SourceTreeIsDirty));

    /// <summary>
    /// Composes the footer presentation lines. Absent metadata (null or
    /// whitespace) is omitted; when no explicit build identifier exists the
    /// build line states so explicitly instead of inventing one.
    /// </summary>
    public static IReadOnlyList<string> FormatFooterLines(string? applicationVersion, string? buildIdentifier, string? commitSha, bool isDirty)
    {
        var lines = new List<string>();

        var version = FormatVersionLine(applicationVersion);
        if (version.Length > 0)
        {
            lines.Add(version);
        }

        lines.Add(FormatBuildLine(buildIdentifier));

        var commit = FormatCommitLine(commitSha, isDirty);
        if (commit is not null)
        {
            lines.Add(commit);
        }

        return lines;
    }

    /// <summary>Composes the footer as a newline-joined multi-line string.</summary>
    public static string FormatFooter(string? applicationVersion, string? buildIdentifier, string? commitSha, bool isDirty) =>
        string.Join("\n", FormatFooterLines(applicationVersion, buildIdentifier, commitSha, isDirty));

    /// <summary>
    /// The version footer line: the semantic application version only. Any
    /// SDK-generated "+source revision" (Git hash) metadata suffix is
    /// removed so the commit is not shown twice; legitimate prerelease
    /// labels (for example "1.2.3-beta.1") are preserved. Returns an empty
    /// string when no version is available, so the line is omitted.
    /// </summary>
    public static string FormatVersionLine(string? applicationVersion)
    {
        var semantic = StripSourceRevision(applicationVersion);
        return semantic is null ? string.Empty : "Version: " + semantic;
    }

    /// <summary>
    /// The build footer line: the complete embedded build identifier, or the
    /// explicit development-build fallback for ordinary development builds.
    /// </summary>
    public static string FormatBuildLine(string? buildIdentifier)
    {
        var buildId = Normalize(buildIdentifier);
        return buildId is null ? "Build: development build" : "Build: " + buildId;
    }

    /// <summary>
    /// The commit footer line: the short Git SHA with the modified/dirty
    /// indicator where applicable. Returns null when no commit metadata is
    /// available; nothing commit-shaped is fabricated.
    /// </summary>
    public static string? FormatCommitLine(string? commitSha, bool isDirty)
    {
        var sha = Normalize(commitSha);
        return sha is null ? null : "Commit: " + (isDirty ? sha + "+dirty" : sha);
    }

    private static string? GetMetadata(string key) =>
        MetadataAssembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == key)?.Value;

    private static string? StripSourceRevision(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var plus = trimmed.IndexOf('+', StringComparison.Ordinal);
        var semantic = plus >= 0 ? trimmed.Substring(0, plus) : trimmed;
        return semantic.Length > 0 ? semantic : null;
    }

    private static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
