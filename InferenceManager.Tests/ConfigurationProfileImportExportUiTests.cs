using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Focused tests for the Manage profiles Importâ€¦/Exportâ€¦ integration:
/// import availability with an empty profile list, export selection
/// requirements, successful import and selection, cancellation at every
/// stage, failed imports, duplicate and reserved name refusal, compatibility
/// warning presentation, export cancellation and overwrite refusal,
/// protected-baseline export, live settings preservation and the absence of
/// any inference lifecycle activity. Synthetic profiles and isolated
/// temporary directories only: no real settings, profiles or credentials.
/// </summary>
public sealed class ConfigurationProfileImportExportUiTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerImportExport-" + Guid.NewGuid().ToString("N"));

    public ConfigurationProfileImportExportUiTests()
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

    private static InferenceServerSettings CreateImportedSettings(int port = 4321) => new()
    {
        SelectedModelPath = "/mnt/ai/Models/incoming.gguf",
        ApiPort = port,
        ContextSize = 4096,
        GpuDevices = ["CUDA0"],
        ApiKey = "imported-key",
    };

    private static ProfilesViewModel CreateViewModel(string directory, out AppServices services)
    {
        services = new AppServices(new SettingsStore(directory));
        return new ProfilesViewModel(services, new ConfigurationProfileStore(directory));
    }

    /// <summary>
    /// Writes one synthetic portable profile document through the shared
    /// credential-free exchange and returns its absolute path.
    /// </summary>
    private string WritePortableDocument(string profileName, string fileName, int port = 4321)
    {
        var profile = new ConfigurationProfile
        {
            Name = profileName,
            Snapshot = CreateImportedSettings(port),
        };
        var path = Path.Combine(_directory, fileName);
        File.WriteAllText(path, ConfigurationProfileExchange.ExportProfile(profile));
        return path;
    }

    // ------------------------------------------------------------------
    // Command availability.
    // ------------------------------------------------------------------

    [Fact]
    public void ImportCommandRemainsAvailableWithAnEmptyProfileList()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            Assert.Empty(viewModel.Profiles);

            // While no picker boundary is wired, import is unavailableâ€¦
            Assert.False(viewModel.ImportProfileCommand.CanExecute(null));

            // â€¦and as soon as it is, import works even with zero saved profiles.
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(null);
            Assert.True(viewModel.ImportProfileCommand.CanExecute(null));
        }
    }

    [Fact]
    public void ExportCommandRequiresASelectedSavedProfile()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "First";
            viewModel.CreateProfileCommand.Execute(null);
            Assert.Single(viewModel.Profiles);

            // The picker boundary alone is not enough: a saved profile must be
            // selected before export becomes available.
            viewModel.SelectedProfile = null;
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(null);
            Assert.False(viewModel.ExportProfileCommand.CanExecute(null));

            viewModel.SelectedProfile = viewModel.Profiles[0];
            Assert.True(viewModel.ExportProfileCommand.CanExecute(null));

            viewModel.SelectedProfile = null;
            Assert.False(viewModel.ExportProfileCommand.CanExecute(null));

            // Nor is a selection enough without the picker boundary.
            viewModel.SelectedProfile = viewModel.Profiles[0];
            viewModel.ExportSavePrompt = null;
            Assert.False(viewModel.ExportProfileCommand.CanExecute(null));
        }
    }

    // ------------------------------------------------------------------
    // Successful import.
    // ------------------------------------------------------------------

    [Fact]
    public async Task SuccessfulImportPersistsAndSelectsTheProfileWithoutApplyingIt()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            services.Settings.ApiKey = "live-key";
            var portBefore = services.Settings.ApiPort;
            var modelBefore = services.Settings.SelectedModelPath;

            var document = WritePortableDocument("Incoming", "incoming.json");
            ProfileImportPreviewRequest? reviewed = null;
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = request =>
            {
                reviewed = request;
                return Task.FromResult<string?>(request.SuggestedName);
            };

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            // The reviewed candidate carries the proposed name; nothing was
            // renamed by the test, so the suggested name is the document name.
            Assert.NotNull(reviewed);
            Assert.Equal("Incoming", reviewed!.ImportedProfile.Name);

            // The profile was persisted and selected, but never applied.
            var imported = Assert.Single(viewModel.Profiles);
            Assert.Equal("Incoming", imported.Name);
            Assert.False(imported.IsProtectedBaseline);
            Assert.Same(imported, viewModel.SelectedProfile);
            Assert.Contains("imported", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("not applied", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            // The persisted storage independently contains exactly one profile.
            var reloaded = new ConfigurationProfileStore(_directory).Load();
            var stored = Assert.Single(reloaded);
            Assert.Equal("Incoming", stored.Name);

            // Live settings and credentials remain untouched.
            Assert.Equal("live-key", services.Settings.ApiKey);
            Assert.Equal(portBefore, services.Settings.ApiPort);
            Assert.Equal(modelBefore, services.Settings.SelectedModelPath);
        }
    }

    [Fact]
    public async Task ImportAcceptingAnEditedNamePersistsTheEditedName()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            var document = WritePortableDocument("Incoming", "incoming.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = _ => Task.FromResult<string?>("Renamed On Review");

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            var imported = Assert.Single(viewModel.Profiles);
            Assert.Equal("Renamed On Review", imported.Name);
            Assert.Same(imported, viewModel.SelectedProfile);
        }
    }

    // ------------------------------------------------------------------
    // Cancellation.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ImportCancellationAtThePickerPersistsNothing()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            var document = WritePortableDocument("Incoming", "incoming.json");
            var previewInvoked = false;
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(null);
            viewModel.ImportPreviewHandler = _ =>
            {
                previewInvoked = true;
                return Task.FromResult<string?>("Anything");
            };

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            Assert.False(previewInvoked);
            Assert.Empty(viewModel.Profiles);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(new ConfigurationProfileStore(_directory).Load());
        }
    }

    [Fact]
    public async Task ImportCancellationAtTheReviewDialogPersistsNothing()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            var document = WritePortableDocument("Incoming", "incoming.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = _ => Task.FromResult<string?>(null);

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.Profiles);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(new ConfigurationProfileStore(_directory).Load());
        }
    }

    // ------------------------------------------------------------------
    // Failed and refused imports.
    // ------------------------------------------------------------------

    [Fact]
    public async Task FailedImportReportsTheFailureAndPreservesExistingState()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Keeper";
            viewModel.CreateProfileCommand.Execute(null);
            services.Settings.ApiKey = "live-key";

            var corrupt = Path.Combine(_directory, "corrupt.json");
            File.WriteAllText(corrupt, "{ not valid json at all");

            var previewInvoked = false;
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(corrupt);
            viewModel.ImportPreviewHandler = _ =>
            {
                previewInvoked = true;
                return Task.FromResult<string?>("Anything");
            };

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            // The review dialog is never reached for an invalid documentâ€¦
            Assert.False(previewInvoked);

            // â€¦and the existing state is preserved exactly.
            var keeper = Assert.Single(viewModel.Profiles);
            Assert.Equal("Keeper", keeper.Name);
            Assert.Same(keeper, viewModel.SelectedProfile);
            Assert.Contains("failed", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("live-key", services.Settings.ApiKey);
        }
    }

    [Fact]
    public async Task ImportOfADuplicateNameIsRefusedWithoutChangingStorage()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Existing";
            viewModel.CreateProfileCommand.Execute(null);
            Assert.Single(viewModel.Profiles);

            var document = WritePortableDocument("Existing", "duplicate.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = _ => Task.FromResult<string?>("Existing");

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            // The existing profile is kept; no duplicate was appended.
            var keeper = Assert.Single(viewModel.Profiles);
            Assert.Equal("Existing", keeper.Name);
            Assert.Contains("refused", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Single(new ConfigurationProfileStore(_directory).Load());
        }
    }

    [Fact]
    public async Task ImportOfTheReservedBaselineNameIsRefusedWithoutChangingStorage()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            var document = WritePortableDocument(
                ConfigurationProfileOperations.ProtectedBaselineName, "reserved.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = _ =>
                Task.FromResult<string?>(ConfigurationProfileOperations.ProtectedBaselineName);

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            Assert.Empty(viewModel.Profiles);
            Assert.Contains("refused", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(new ConfigurationProfileStore(_directory).Load());
        }
    }

    [Fact]
    public async Task CompatibilityWarningsArePresentedToTheReviewDialog()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            var document = WritePortableDocument("Incoming", "incoming.json");
            ProfileImportPreviewRequest? reviewed = null;
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = request =>
            {
                reviewed = request;
                return Task.FromResult<string?>(null);
            };

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            // The imported snapshot references GPU device identifiers, so the
            // review dialog receives a compatibility warning for them.
            Assert.NotNull(reviewed);
            Assert.Contains(
                reviewed!.CompatibilityWarnings,
                warning => warning.Contains("GPU", StringComparison.OrdinalIgnoreCase));
        }
    }

    // ------------------------------------------------------------------
    // Export.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExportCancellationLeavesNoFileBehind()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            string? suggested = null;
            viewModel.ExportSavePrompt = name =>
            {
                suggested = name;
                return Task.FromResult<string?>(null);
            };

            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.Equal("Exporter.json", suggested);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Path.Combine(_directory, "Exporter.json"), Directory.GetFiles(_directory));
        }
    }

    [Fact]
    public async Task ExportCancellationNeverInvokesAnyOverwriteConfirmation()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var dedicatedCount = 0;
            var ordinaryCount = 0;
            viewModel.ExportOverwriteConfirmationHandler = (_, _) =>
            {
                dedicatedCount++;
                return Task.FromResult(true);
            };
            viewModel.OverwriteConfirmationHandler = (_, _) =>
            {
                ordinaryCount++;
                return Task.FromResult(true);
            };

            // Snapshot the store's own files: cancellation must add nothing.
            var before = Directory.GetFiles(_directory).OrderBy(f => f, StringComparer.Ordinal).ToArray();

            // A dismissed destination dialog returns null: no overwrite
            // confirmation may run and nothing may be written.
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(null);
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            // An unsupported storage provider is reported distinctly, still
            // without any overwrite confirmation.
            viewModel.ExportSavePrompt = _ => throw new NotSupportedException("provider unavailable");
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.Equal(0, dedicatedCount);
            Assert.Equal(0, ordinaryCount);
            Assert.Equal(before, Directory.GetFiles(_directory).OrderBy(f => f, StringComparer.Ordinal).ToArray());
        }
    }

    [Fact]
    public async Task ExportOverwriteRequiresExplicitConfirmation()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var destination = Path.Combine(_directory, "existing-export.json");
            File.WriteAllText(destination, "sentinel content");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);

            // The default overwrite confirmation refuses: the file is untouched.
            await viewModel.ExportProfileCommand.ExecuteAsync(null);
            Assert.Equal("sentinel content", File.ReadAllText(destination));
            Assert.Contains("unchanged", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            // With explicit authorisation the destination is replaced.
            viewModel.OverwriteConfirmationHandler = (_, _) => Task.FromResult(true);
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            var exported = ConfigurationProfileExchange.ImportProfile(File.ReadAllText(destination));
            Assert.True(exported.Success);
            Assert.Equal("Exporter", exported.Profile!.Name);
            Assert.Contains("exported", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void SuggestExportFileNameProducesFilesystemSafeNames()
    {
        Assert.Equal("My Profile.json", ConfigurationProfileExchange.SuggestExportFileName("My Profile"));

        // Every character invalid in file names on the current platform is
        // replaced with an underscore (platform-specific character sets).
        var invalidProbe = new string(Path.GetInvalidFileNameChars().Where(character => character != '\0').ToArray());
        if (invalidProbe.Length > 0)
        {
            Assert.Equal(new string('_', invalidProbe.Length) + ".json",
                ConfigurationProfileExchange.SuggestExportFileName(invalidProbe));
        }

        Assert.Equal("profile.json", ConfigurationProfileExchange.SuggestExportFileName(null));
        Assert.Equal("profile.json", ConfigurationProfileExchange.SuggestExportFileName("   "));
        Assert.Equal("name.json", ConfigurationProfileExchange.SuggestExportFileName("name..."));

        var longName = ConfigurationProfileExchange.SuggestExportFileName(new string('x', 500));
        Assert.True(longName.Length <= "x".Length * 80 + ".json".Length);
        Assert.EndsWith(".json", longName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProtectedBaselineExportsAsAnOrdinaryPortableProfileWithoutCredentials()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            services.Settings.ApiKey = "never-exported-key";
            viewModel.CreateProtectedBaselineCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var destination = Path.Combine(_directory, "baseline-export.json");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);

            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.True(File.Exists(destination));
            var document = File.ReadAllText(destination);

            // Credentials are never exportedâ€¦
            Assert.DoesNotContain("never-exported-key", document, StringComparison.Ordinal);

            // â€¦and the exported document imports back as an ordinary profile.
            var reimported = ConfigurationProfileExchange.ImportProfile(document);
            Assert.True(reimported.Success);
            Assert.NotNull(reimported.Profile);
            Assert.False(reimported.Profile!.IsProtectedBaseline);
            Assert.Equal(ConfigurationProfileOperations.ProtectedBaselineName, reimported.Profile.Name);
        }
    }

    // ------------------------------------------------------------------
    // Safety invariants across every operation.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ImportAndExportNeverTouchLiveSettingsOrTriggerTheInferenceLifecycle()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            services.Settings.ApiKey = "live-key";
            services.Settings.ApiPort = 1234;
            var modelBefore = services.Settings.SelectedModelPath;
            var stateBefore = services.ServerController.State;

            var document = WritePortableDocument("Incoming", "incoming.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);
            viewModel.ImportPreviewHandler = _ => Task.FromResult<string?>("Incoming");
            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            viewModel.SelectedProfile = viewModel.Profiles[0];
            var destination = Path.Combine(_directory, "roundtrip.json");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            // Live settings, including unsaved changes, are untouchedâ€¦
            Assert.Equal("live-key", services.Settings.ApiKey);
            Assert.Equal(1234, services.Settings.ApiPort);
            Assert.Equal(modelBefore, services.Settings.SelectedModelPath);

            // â€¦and no inference lifecycle action was ever requested.
            Assert.Equal(stateBefore, services.ServerController.State);
            Assert.Equal(ServerState.Stopped, services.ServerController.State);
        }
    }

    // ------------------------------------------------------------------
    // Task 9e.2b.1 regressions: local path conversion, exact destinations,
    // unsupported providers, missing preview handler and safe filenames.
    // ------------------------------------------------------------------

    /// <summary>
    /// Dynamic proxy for the [NotClientImplementable] IStorageItem: Avalonia
    /// 12 deliberately includes a member whose name is not a valid C#
    /// identifier so client code cannot implement the interface directly,
    /// while DispatchProxy (Reflection.Emit) can. This lets the tests supply
    /// storage items with provider-shaped URIs and still exercise the actual
    /// production conversion (StorageProviderExtensions.TryGetLocalPath).
    /// </summary>
    public class StorageItemProxy : DispatchProxy
    {
        public string ItemName { get; set; } = string.Empty;
        public Uri ItemPath { get; set; } = new Uri("file:///probe");

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? arguments) =>
            targetMethod?.Name switch
            {
                "get_Name" => ItemName,
                "get_Path" => ItemPath,
                "get_CanBookmark" => false,
                _ => null,
            };
    }

    /// <summary>
    /// Creates a storage item whose <see cref="IStorageItem.Path"/> is the
    /// per-segment escaped file:// URI native providers produce for names
    /// containing spaces, '#' and non-ASCII characters.
    /// </summary>
    private static IStorageItem CreateFileStorageItem(string directory, string fileName)
    {
        var proxy = DispatchProxy.Create<IStorageItem, StorageItemProxy>();
        ((StorageItemProxy)proxy).ItemPath =
            new Uri("file:///" + directory.Replace('\\', '/') + "/" + Uri.EscapeDataString(fileName));
        ((StorageItemProxy)proxy).ItemName = fileName;
        return proxy;
    }

    [Fact]
    public void TryGetLocalPathRestoresSpacesHashAndUnicodeExactlyOnce()
    {
        // The native provider escapes the name once (spaces → %20, '#' → %23,
        // é → %C3%A9); the production conversion must decode it exactly once.
        var name = "Verified baseline #1 é.json";
        var item = CreateFileStorageItem(_directory, name);

        var localPath = StorageProviderExtensions.TryGetLocalPath(item);

        Assert.Equal(Path.Combine(_directory, name), localPath);
    }

    [Fact]
    public void TryGetLocalPathNeverDoubleDecodesLiteralPercentSequences()
    {
        // A file literally named "report %20final.json" is escaped by the
        // provider as "report%2520final.json"; decoding must restore the
        // literal "%20", never collapse it twice.
        var name = "report %20final.json";
        Assert.Contains("%2520", Uri.EscapeDataString(name), StringComparison.Ordinal);

        var item = CreateFileStorageItem(_directory, name);

        var localPath = StorageProviderExtensions.TryGetLocalPath(item);

        Assert.Equal(Path.Combine(_directory, name), localPath);
    }

    [Fact]
    public void TryGetLocalPathReturnsNullForNonFileProviders()
    {
        // Android content: paths and browser-isolated items expose no local
        // path; the conversion returns null instead of throwing so the view
        // can report the unsupported provider distinctly.
        var proxy = DispatchProxy.Create<IStorageItem, StorageItemProxy>();
        ((StorageItemProxy)proxy).ItemPath = new Uri("content://media/external/file/1");

        Assert.Null(StorageProviderExtensions.TryGetLocalPath(proxy));
    }

    [Fact]
    public async Task UnsupportedStorageProviderIsReportedDistinctlyFromCancellation()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            // Import: an unsupported provider is reported as unavailable…
            viewModel.ImportOpenPrompt = () => throw new NotSupportedException("content: paths");
            await viewModel.ImportProfileCommand.ExecuteAsync(null);
            Assert.Contains("unavailable", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(viewModel.Profiles);

            // …while a cancellation keeps its own wording.
            viewModel.ImportOpenPrompt = () => throw new OperationCanceledException();
            await viewModel.ImportProfileCommand.ExecuteAsync(null);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            // Export behaves the same way and never writes a file.
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            viewModel.ExportSavePrompt = _ => throw new NotSupportedException("no local paths");
            await viewModel.ExportProfileCommand.ExecuteAsync(null);
            Assert.Contains("unavailable", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            viewModel.ExportSavePrompt = _ => throw new OperationCanceledException();
            await viewModel.ExportProfileCommand.ExecuteAsync(null);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            // No export document was ever written: the only file in the
            // directory is the store's own persisted state.
            var written = Directory.GetFiles(_directory);
            Assert.All(written, file => Assert.NotEqual("Exporter.json", Path.GetFileName(file)));
        }
    }

    [Fact]
    public async Task ExportUsesTheExactDestinationAndReimportsCleanly()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Verified baseline #1 é";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            // Spaces, '#' and non-ASCII characters survive the export exactly.
            var destination = Path.Combine(_directory, "Verified baseline #1 é.json");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.True(File.Exists(destination));
            var reimported = ConfigurationProfileExchange.ImportProfile(File.ReadAllText(destination));
            Assert.True(reimported.Success);
            Assert.Equal("Verified baseline #1 é", reimported.Profile!.Name);
        }
    }

    [Fact]
    public async Task MissingPreviewHandlerSafelyRefusesImportWithoutPersisting()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            // Only the picker boundary is wired; the preview handler is left
            // at its default refusal and must never throw or persist.
            var document = WritePortableDocument("Incoming", "incoming.json");
            viewModel.ImportOpenPrompt = () => Task.FromResult<string?>(document);

            await viewModel.ImportProfileCommand.ExecuteAsync(null);

            // The default refusal leaves the profile list empty; only the
            // synthetic import document itself exists in the directory.
            Assert.Empty(viewModel.Profiles);
            Assert.Contains("cancelled", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(new[] { "incoming.json" }, Directory.GetFiles(_directory).Select(Path.GetFileName));
        }
    }

    [Fact]
    public void SuggestExportFileNameHandlesReservedWindowsDeviceNames()
    {
        // Windows reserves device names regardless of the extension, so the
        // suggestion is prefixed rather than emitting "CON.json".
        Assert.Equal("_CON.json", ConfigurationProfileExchange.SuggestExportFileName("CON"));
        Assert.Equal("_com9.json", ConfigurationProfileExchange.SuggestExportFileName("com9"));
        Assert.Equal("_LPT1.json", ConfigurationProfileExchange.SuggestExportFileName("LPT1"));
        Assert.Equal("_nul.json", ConfigurationProfileExchange.SuggestExportFileName("nul"));

        // Ordinary names are unaffected.
        Assert.Equal("Verified baseline.json", ConfigurationProfileExchange.SuggestExportFileName("Verified baseline"));
    }

    [Fact]
    public void SuggestExportFileNameTruncatesWithoutSplittingSurrogatePairs()
    {
        // 79 ASCII characters followed by an astral character: a naive cut at
        // 80 would leave a lone high surrogate; the cut must back off instead.
        var suggestion = ConfigurationProfileExchange.SuggestExportFileName(new string('x', 79) + "\U0001F680");

        Assert.Equal(new string('x', 79) + ".json", suggestion);
    }

    // ------------------------------------------------------------------
    // Task 9e.2b.2 regressions: stem limit with protective prefix and the
    // single dedicated export overwrite confirmation.
    // ------------------------------------------------------------------

    [Fact]
    public void ReservedNamePrefixKeepsTheStemWithinTheLimit()
    {
        // "CON." + 76 ASCII characters is an 80-character stem; adding the
        // protective underscore must not push it past 80 UTF-16 code units.
        var suggestion = ConfigurationProfileExchange.SuggestExportFileName("CON." + new string('x', 76));

        Assert.Equal("_CON." + new string('x', 75) + ".json", suggestion);
        Assert.Equal(80, suggestion.Length - ".json".Length);
    }

    [Fact]
    public void ReservedNameTruncationStaysSurrogateSafe()
    {
        // The cut lands exactly on a high surrogate of the astral character:
        // the cut must back off one position and keep the pair intact.
        var suggestion = ConfigurationProfileExchange.SuggestExportFileName(
            "CON." + new string('x', 74) + "\U0001F680" + new string('y', 5));

        Assert.Equal("_CON." + new string('x', 74) + ".json", suggestion);
        // Backing off one code unit to preserve the surrogate pair leaves the
        // stem at 79 units; the contract is that it never exceeds 80.
        Assert.True(suggestion.Length - ".json".Length <= 80);
    }

    /// <summary>9e.2b.3: exporting to a destination that does not yet exist must
    /// never request overwrite confirmation, on any platform.</summary>
    [Fact]
    public async Task ExportToANewDestinationNeverRequestsOverwriteConfirmation()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var dedicatedCount = 0;
            viewModel.ExportOverwriteConfirmationHandler = (_, _) =>
            {
                dedicatedCount++;
                return Task.FromResult(true);
            };

            var destination = Path.Combine(_directory, "fresh-export.json");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);

            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.Equal(0, dedicatedCount);
            Assert.Contains("exported", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(destination));

            var exported = ConfigurationProfileExchange.ImportProfile(File.ReadAllText(destination));
            Assert.True(exported.Success);
            Assert.Equal("Exporter", exported.Profile!.Name);
        }
    }

    /// <summary>9e.2b.3: a destination that appears after the picker returned its
    /// choice must never be silently replaced — the confirmation gate still applies.</summary>
    [Fact]
    public async Task DestinationAppearingAfterSelectionIsNeverSilentlyReplaced()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var destination = Path.Combine(_directory, "appearing.json");
            viewModel.ExportSavePrompt = _ =>
            {
                // Simulate the file appearing after the picker returned its choice.
                File.WriteAllText(destination, "sentinel content");
                return Task.FromResult<string?>(destination);
            };

            // The default confirmation refuses: the sentinel must survive untouched.
            await viewModel.ExportProfileCommand.ExecuteAsync(null);
            Assert.Equal("sentinel content", File.ReadAllText(destination));
            Assert.Contains("unchanged", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);

            // With explicit authorisation the destination is replaced and reimports cleanly.
            viewModel.ExportOverwriteConfirmationHandler = (_, _) => Task.FromResult(true);
            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            var exported = ConfigurationProfileExchange.ImportProfile(File.ReadAllText(destination));
            Assert.True(exported.Success);
            Assert.Equal("Exporter", exported.Profile!.Name);
        }
    }

    [Fact]
    public async Task ExportOverwriteUsesTheDedicatedConfirmationExactlyOnce()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var destination = Path.Combine(_directory, "existing-export.json");
            File.WriteAllText(destination, "sentinel content");
            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);

            var dedicatedCount = 0;
            var ordinaryCount = 0;
            viewModel.ExportOverwriteConfirmationHandler = (_, _) =>
            {
                dedicatedCount++;
                return Task.FromResult(true);
            };
            viewModel.OverwriteConfirmationHandler = (_, _) =>
            {
                ordinaryCount++;
                return Task.FromResult(true);
            };

            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            // Exactly one file-specific confirmation, never the ordinary
            // profile overwrite prompt.
            Assert.Equal(1, dedicatedCount);
            Assert.Equal(0, ordinaryCount);

            var exported = ConfigurationProfileExchange.ImportProfile(File.ReadAllText(destination));
            Assert.True(exported.Success);
            Assert.Equal("Exporter", exported.Profile!.Name);
        }
    }

    [Fact]
    public async Task DedicatedConfirmationRefusalPreservesExistingDestinationBytes()
    {
        var viewModel = CreateViewModel(_directory, out var services);
        using (services)
        {
            viewModel.NewProfileName = "Exporter";
            viewModel.CreateProfileCommand.Execute(null);
            viewModel.SelectedProfile = viewModel.Profiles[0];

            var destination = Path.Combine(_directory, "existing-export.json");
            var sentinel = Encoding.UTF8.GetBytes("sentinel bytes must survive");
            File.WriteAllBytes(destination, sentinel);

            viewModel.ExportSavePrompt = _ => Task.FromResult<string?>(destination);
            viewModel.ExportOverwriteConfirmationHandler = (_, _) => Task.FromResult(false);

            await viewModel.ExportProfileCommand.ExecuteAsync(null);

            Assert.Contains("unchanged", viewModel.StatusText, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(sentinel, File.ReadAllBytes(destination));
        }
    }
}