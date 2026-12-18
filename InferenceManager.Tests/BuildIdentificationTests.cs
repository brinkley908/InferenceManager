using System.Reflection;
using InferenceManager.UI;

namespace InferenceManager.Tests;

/// <summary>
/// Focused regression tests for build identification: the version surfaced by
/// the sidebar footer must come from the assembly metadata embedded at compile
/// time, missing metadata must fall back explicitly rather than inventing
/// values, and distinct build identifiers must produce distinct identifiers.
/// </summary>
public sealed class BuildIdentificationTests
{
    [Fact]
    public void FooterText_PresentsTheSemanticVersionWithoutRepeatingTheGitHashSuffix()
    {
        var informationalVersion = typeof(BuildInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        Assert.False(string.IsNullOrWhiteSpace(informationalVersion));
        Assert.Equal(informationalVersion, BuildInfo.ApplicationVersion);

        // The footer's version line shows the semantic version only; any
        // SDK-generated "+source revision" (Git hash) metadata suffix must not
        // be repeated there, since the commit line already presents it.
        var semantic = informationalVersion!.Split('+', 2)[0];
        var lines = BuildInfo.FooterText.Split('\n');
        Assert.Equal("Version: " + semantic, lines[0]);
        Assert.Equal(semantic, BuildInfo.FormatVersionLine(informationalVersion).Substring("Version: ".Length));
    }

    [Fact]
    public void VersionLine_StripsTheSourceRevisionSuffix_WhilePreservingPrereleaseLabels()
    {
        // An informational version of "1.2.3-beta.1+9a5621eabcdef" carries a
        // legitimate prerelease label that must be preserved, plus an SDK
        // source-revision suffix that duplicates the commit line and must be
        // removed from the version line.
        var line = BuildInfo.FormatVersionLine("1.2.3-beta.1+9a5621eabcdef");
        Assert.Equal("Version: 1.2.3-beta.1", line);

        Assert.Equal("Version: 1.2.3", BuildInfo.FormatVersionLine("1.2.3"));
        Assert.Equal(string.Empty, BuildInfo.FormatVersionLine(null));
    }

    [Fact]
    public void FooterText_FallsBackExplicitly_WhenNoBuildIdentifierWasSupplied()
    {
        // Ordinary development builds embed no BuildId metadata; the footer must
        // state that fact rather than invent an identifier or a timestamp.
        var footer = BuildInfo.FormatFooter(applicationVersion: "1.2.3", buildIdentifier: null, commitSha: null, isDirty: false);

        Assert.Contains("development build", footer);
        Assert.DoesNotContain("build 2", footer.Replace("development build", string.Empty));
    }

    [Fact]
    public void FooterText_IncludesBuildIdentifierCommitAndDirtyIndicator()
    {
        var clean = BuildInfo.FormatFooter("1.2.3", "20261218163500Z", "9a5621e", isDirty: false);
        var cleanLines = clean.Split('\n');
        Assert.Equal("Version: 1.2.3", cleanLines[0]);
        Assert.Equal("Build: 20261218163500Z", cleanLines[1]);
        Assert.Equal("Commit: 9a5621e", cleanLines[2]);
        Assert.Equal(3, cleanLines.Length);
        Assert.DoesNotContain("dirty", clean);

        var dirty = BuildInfo.FormatFooter("1.2.3", "20261218163500Z", "9a5621e", isDirty: true);
        Assert.Contains("Commit: 9a5621e+dirty", dirty);
    }

    [Fact]
    public void FooterText_DiffersForDifferentBuildIdentifiers()
    {
        var first = BuildInfo.FormatFooter("1.2.3", "20261218163500Z", null, isDirty: false);
        var second = BuildInfo.FormatFooter("1.2.3", "20261218163501Z", null, isDirty: false);

        Assert.NotEqual(first, second);
        Assert.Contains("20261218163500Z", first);
        Assert.Contains("20261218163501Z", second);
    }

    [Fact]
    public void FooterText_OmitsMissingGitMetadata_WithoutInventingValues()
    {
        var footer = BuildInfo.FormatFooter("1.2.3", "20261218163500Z", null, isDirty: false);

        // Only the version and build identifier lines are present; no
        // commit-shaped placeholder is fabricated for unavailable Git metadata.
        var lines = footer.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal("Version: 1.2.3", lines[0]);
        Assert.Equal("Build: 20261218163500Z", lines[1]);
    }

    [Fact]
    public void EmbeddedMetadata_IsConsistentWithExposedProperties()
    {
        // The footer shown at runtime must be composed from the values actually
        // embedded in the compiled assembly.
        var attributes = typeof(BuildInfo).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

        var expectedBuildId = attributes.TryGetValue("BuildId", out var buildId) && !string.IsNullOrWhiteSpace(buildId) ? buildId : null;
        var expectedCommit = attributes.TryGetValue("SourceCommit", out var commit) && !string.IsNullOrWhiteSpace(commit) ? commit : null;
        var expectedDirty = attributes.TryGetValue("SourceDirty", out var dirty) && dirty == "true";

        Assert.Equal(expectedBuildId, string.IsNullOrWhiteSpace(BuildInfo.BuildIdentifier) ? null : BuildInfo.BuildIdentifier);
        Assert.Equal(expectedCommit, string.IsNullOrWhiteSpace(BuildInfo.SourceCommit) ? null : BuildInfo.SourceCommit);
        Assert.Equal(expectedDirty, BuildInfo.SourceTreeIsDirty);
        Assert.Equal(BuildInfo.FormatFooter(BuildInfo.ApplicationVersion, BuildInfo.BuildIdentifier, BuildInfo.SourceCommit, BuildInfo.SourceTreeIsDirty), BuildInfo.FooterText);
    }
}