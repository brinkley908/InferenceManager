using System;
using System.IO;
using System.Linq;
using InferenceManager.Core;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Focused regression coverage for the controlled Linux export destination
/// dialog's production decision logic (Task 9e.2b.5). The tests exercise the
/// same <see cref="ExportDestinationSelection"/> class the dialog drives, so
/// the acceptance/cancellation mechanism itself — not a mocked picker — is
/// what is verified: validation must never expose an accepted destination, and
/// every cancellation path must leave it null. Synthetic data and isolated
/// temporary directories only.
/// </summary>
public sealed class ExportDestinationSelectionTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerExportSelection-" + Guid.NewGuid().ToString("N"));

    public ExportDestinationSelectionTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    // ------------------------------------------------------------------
    // Cancellation safety (Correction 1).
    // ------------------------------------------------------------------

    [Fact]
    public void AnInitiallyValidSuggestedFileNameNeverCountsAsAcceptance()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("Verified baseline.json");

        // Validation is happy, but acceptance has not happened.
        Assert.Null(selection.ValidationIssue);
        Assert.NotNull(selection.CandidateDestination);
        Assert.Null(selection.AcceptedDestination);

        // Only the explicit Export click can accept…
        Assert.Equal(selection.CandidateDestination, selection.Accept(), ignoreCase: true);
    }

    [Fact]
    public void CancellationAfterAValidFileNameYieldsNoDestination()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("profile.json");

        // Cancel (Cancel button, Escape or window closure) keeps acceptance null.
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);
        Assert.Null(selection.AcceptedDestination);
    }

    [Fact]
    public void CancellationClearsAnyPreviouslyAcceptedDestination()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("profile.json");
        Assert.NotNull(selection.Accept());

        // A later cancellation — e.g. the user reopens and dismisses — must
        // never leave a stale accepted destination behind.
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);
    }

    [Fact]
    public void AnInvalidFileNameBlocksAcceptanceEntirely()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);

        var invalidProbe = new string(Path.GetInvalidFileNameChars().Where(character => character != '\0').ToArray());
        Assert.NotEmpty(invalidProbe);

        foreach (var name in new[] { "bad" + invalidProbe[0] + ".json", "..", "..\\..\\evil.json", "a/b.json", ".json" })
        {
            selection.SetFileName(name);
            Assert.NotNull(selection.ValidationIssue);
            Assert.Null(selection.CandidateDestination);

            // Acceptance can never succeed while the candidate is invalid.
            Assert.Null(selection.Accept());
            Assert.Null(selection.AcceptedDestination);
        }

        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void ChangingTheFolderThenCancellingExposesNothingStale()
    {
        var first = Path.Combine(_directory, "first");
        var second = Path.Combine(_directory, "second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);

        var selection = new ExportDestinationSelection();
        selection.SetFolder(first);
        selection.SetFileName("profile.json");
        Assert.NotNull(selection.Accept());

        // A failed or changed folder selection followed by cancellation must
        // never expose the earlier accepted path.
        selection.SetFolder(Path.Combine(_directory, "does-not-exist"));
        Assert.NotNull(selection.ValidationIssue);
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);
    }

    // ------------------------------------------------------------------
    // Destination construction and folder validation (Correction 3).
    // ------------------------------------------------------------------

    [Fact]
    public void AcceptReturnsTheExactResolvedDestinationForTheSelectedFolder()
    {
        var folder = Path.Combine(_directory, "exports");
        Directory.CreateDirectory(folder);

        var selection = new ExportDestinationSelection();
        selection.SetFolder(folder);
        selection.SetFileName("my export #1 %20 été.json");
        Assert.Null(selection.ValidationIssue);

        var accepted = selection.Accept();
        Assert.NotNull(accepted);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(folder, "my export #1 %20 été.json")),
            accepted,
            ignoreCase: true);
        Assert.Equal("my export #1 %20 été.json", Path.GetFileName(accepted));

        // Validation and acceptance never write anything by themselves.
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void AFolderWithATrailingSeparatorResolvesCorrectly()
    {
        var folder = Path.Combine(_directory, "trailing");
        Directory.CreateDirectory(folder);

        // Both separator styles must be normalised, on every platform.
        foreach (var supplied in new[] { folder, folder + Path.DirectorySeparatorChar, folder + Path.AltDirectorySeparatorChar })
        {
            var destination = ConfigurationProfileExchange.ResolveExportDestination(supplied, "notes.json");
            Assert.Equal(
                Path.GetFullPath(Path.Combine(folder, "notes.json")),
                destination,
                ignoreCase: true);
            Assert.Equal(Path.GetFullPath(folder), Path.GetDirectoryName(destination)!, ignoreCase: true);
        }

        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void AFileSystemRootFolderIsAcceptedWithoutWritingToIt()
    {
        // The test's own temporary directory acts as the "filesystem root"
        // stand-in: a folder with nothing after it. Resolution must compare
        // normalised parent directories, not string prefixes.
        var destination = ConfigurationProfileExchange.ResolveExportDestination(_directory, "root-level.json");
        Assert.Equal(
            Path.GetFullPath(Path.Combine(_directory, "root-level.json")),
            destination,
            ignoreCase: true);
        Assert.Equal(Path.GetFullPath(_directory), Path.GetDirectoryName(destination)!, ignoreCase: true);

        // Resolution alone never creates anything.
        Assert.Empty(Directory.GetFiles(_directory));

        // The same holds through the selection decision logic.
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("root-level.json");
        Assert.Null(selection.ValidationIssue);
        Assert.NotNull(selection.Accept());
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void TheFileNameExtensionPolicyIsAppliedThroughTheSelectionLogic()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);

        // Missing extension: appended automatically, acceptance still gated.
        selection.SetFileName("notes");
        Assert.Null(selection.ValidationIssue);
        Assert.EndsWith("notes.json", selection.CandidateDestination, StringComparison.OrdinalIgnoreCase);
        Assert.Null(selection.AcceptedDestination);

        // Explicit non-.json extension: rejected inline.
        selection.SetFileName("notes.txt");
        Assert.NotNull(selection.ValidationIssue);
        Assert.Null(selection.Accept());

        // A name that is solely ".json": rejected.
        selection.SetFileName(".json");
        Assert.NotNull(selection.ValidationIssue);
        Assert.Null(selection.Accept());

        // Back to valid: acceptance works again.
        selection.SetFileName("notes.json");
        Assert.Null(selection.ValidationIssue);
        Assert.NotNull(selection.Accept());
    }

    // ------------------------------------------------------------------
    // 9e.2b.6: edited filename, stale acceptance and cancellation coverage.
    // ------------------------------------------------------------------

    [Fact]
    public void EditingTheSuggestedFileNameChangesTheResolvedPathAndAcceptanceUsesIt()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("suggested.json");
        var suggested = selection.CandidateDestination;
        Assert.NotNull(suggested);

        // The user edits the textbox: every edit flows into the selection.
        selection.SetFileName("my edited name.json");
        Assert.Null(selection.ValidationIssue);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(_directory, "my edited name.json")),
            selection.CandidateDestination,
            ignoreCase: true);

        // Acceptance uses the edited filename, never the original suggestion.
        var accepted = selection.Accept();
        Assert.NotNull(accepted);
        Assert.Equal(selection.CandidateDestination, accepted, ignoreCase: true);
        Assert.NotEqual(suggested, accepted);
    }

    [Fact]
    public void InvalidInputFollowingPreviousAcceptanceClearsTheResult()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("first.json");
        Assert.NotNull(selection.Accept());

        // Editing to an invalid name invalidates the earlier acceptance.
        selection.SetFileName("bad.txt");
        Assert.Null(selection.AcceptedDestination);
        Assert.Null(selection.Accept());
    }

    [Fact]
    public void FolderChangeFollowingAcceptanceClearsTheResult()
    {
        var other = Path.Combine(_directory, "other");
        Directory.CreateDirectory(other);

        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("first.json");
        Assert.NotNull(selection.Accept());

        // Any folder change invalidates the previous acceptance.
        selection.SetFolder(other);
        Assert.Null(selection.AcceptedDestination);
    }

    [Fact]
    public void FailedAcceptanceNeverReturnsAStaleDestination()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("first.json");
        Assert.NotNull(selection.Accept());

        // The Atlas-reproduced sequence: accept a valid name, enter an invalid
        // one, accept again — the failed acceptance must return null, never the
        // stale earlier destination.
        selection.SetFileName("bad.txt");
        Assert.Null(selection.Accept());
        Assert.Null(selection.AcceptedDestination);

        // Correcting the input restores acceptability without stale state.
        selection.SetFileName("second.json");
        Assert.NotNull(selection.Accept());
        Assert.EndsWith("second.json", selection.AcceptedDestination, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CancellationPreservesExistingFilesByteForByte()
    {
        var existing = Path.Combine(_directory, "sentinel.json");
        File.WriteAllText(existing, "original contents");

        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("sentinel.json");

        // Even with a fully valid candidate targeting an existing file, every
        // cancellation leaves the destination byte-for-byte unchanged.
        selection.Cancel();
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);
        Assert.Equal("original contents", File.ReadAllText(existing));
        Assert.Single(Directory.GetFiles(_directory));
    }

    [Fact]
    public void CorrectedValidInputFollowingInvalidInputCanBeAccepted()
    {
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);

        selection.SetFileName("bad.txt");
        Assert.NotNull(selection.ValidationIssue);
        Assert.Null(selection.Accept());

        selection.SetFileName("fixed.json");
        Assert.Null(selection.ValidationIssue);
        Assert.NotNull(selection.Accept());
        Assert.Equal(
            Path.GetFullPath(Path.Combine(_directory, "fixed.json")),
            selection.AcceptedDestination,
            ignoreCase: true);
    }

    [Fact]
    public void CancellationNeverProducesADestinationEvenAfterAValidAcceptance()
    {
        // Regression anchor for the release-blocking 9e.2b.4 defect: the
        // accepted destination existed during mere validation, so dismissing
        // the dialog wrote a file. Every dismissal path now yields null and
        // no file is ever created by the selection logic itself.
        var selection = new ExportDestinationSelection();
        selection.SetFolder(_directory);
        selection.SetFileName("profile.json");

        Assert.NotNull(selection.Accept());
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);

        // Repeated acceptance after cancellation is safe in both directions.
        Assert.Null(selection.AcceptedDestination);
        Assert.NotNull(selection.Accept());
        selection.Cancel();
        Assert.Null(selection.AcceptedDestination);

        Assert.Empty(Directory.GetFiles(_directory));
    }
}