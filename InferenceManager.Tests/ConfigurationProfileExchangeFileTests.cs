using System.Text;
using System.Text.Json;
using InferenceManager.Core;

namespace InferenceManager.Tests;

/// <summary>
/// Focused tests for the safe file handling and persistence foundation of
/// profile exchange: bounded encoding-safe import reading, destination
/// protected atomic export writing, failure-aware profile storage loading
/// and import name guards. All data is synthetic and every file lives in
/// an isolated temporary directory; no real settings, profiles or
/// credentials are ever read or written.
/// </summary>
public sealed class ConfigurationProfileExchangeFileTests : IDisposable
{
    private const string SyntheticSecret = "synthetic-credential-value-9e2a";

    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "InferenceManagerProfileFiles-" + Guid.NewGuid().ToString("N"));

    public ConfigurationProfileExchangeFileTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup only.
        }
    }

    private string TempFile(string name) => Path.Combine(_directory, name);

    private static ConfigurationProfile CreateSyntheticProfile(string name = "FileRoundTrip")
    {
        var settings = new InferenceServerSettings
        {
            LlamaServerPath = "/opt/llama.cpp/llama-server",
            ApiHost = "192.168.1.149",
            ApiPort = 4321,
            ContextSize = 8192,
            ParallelSlots = 2,
            ApiKey = SyntheticSecret,
            EnableVision = true,
            SelectedProjectorPath = "/mnt/ai/Models/projector-mmproj.gguf",
        };

        return ConfigurationProfileOperations.CreateProfile(name, settings);
    }

    private static string ValidDocument() =>
        ConfigurationProfileExchange.ExportProfile(
            ConfigurationProfileOperations.CreateProfile("RoundTrip", new InferenceServerSettings()));

    // ---- Safe import file reading ----

    [Fact]
    public void ImportFromFileRoundTripsAValidExportWithFreshOrdinaryIdentity()
    {
        var source = CreateSyntheticProfile();
        var export = ConfigurationProfileExchange.ExportProfileToFile(source, TempFile("roundtrip.json"));
        Assert.True(export.Success, string.Join("; ", export.Errors));
        Assert.Equal(Path.GetFullPath(TempFile("roundtrip.json")), export.DestinationPath, ignoreCase: true);

        var import = ConfigurationProfileExchange.ImportProfileFromFile(export.DestinationPath!);
        Assert.True(import.Success, string.Join("; ", import.Errors));

        var imported = import.Profile!;
        Assert.Equal(source.Name, imported.Name);
        Assert.NotEqual(source.Id, imported.Id); // fresh ordinary identity
        Assert.False(imported.IsProtectedBaseline);
        Assert.Equal(source.Snapshot!.ApiKey, imported.Snapshot!.ApiKey); // credentials never travel
        Assert.Null(imported.Snapshot!.ApiKey);

        var comparison = ConfigurationComparer.Compare(source.Snapshot, imported.Snapshot);
        Assert.Equal(0, comparison.TotalDifferences);
    }

    [Fact]
    public void ImportFromFileAcceptsAnOptionalUtf8Bom()
    {
        var documentBytes = Encoding.UTF8.GetBytes(ValidDocument());
        var withBom = new byte[documentBytes.Length + 3];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        documentBytes.CopyTo(withBom, 3);
        File.WriteAllBytes(TempFile("bom.json"), withBom);

        var result = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("bom.json"));
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("RoundTrip", result.Profile!.Name);
    }

    [Fact]
    public void ImportFromFileRejectsMalformedUtf8WithAControlledError()
    {
        // A valid ASCII document with one byte replaced by an invalid
        // UTF-8 sequence (0xFF is never valid UTF-8).
        var bytes = Encoding.UTF8.GetBytes(ValidDocument());
        bytes[bytes.Length / 2] = 0xFF;
        File.WriteAllBytes(TempFile("malformed.json"), bytes);

        var result = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("malformed.json"));
        Assert.False(result.Success);
        Assert.Null(result.Profile);
        Assert.Single(result.Errors);
        Assert.Equal("The profile file is not valid UTF-8 text.", result.Errors[0]);
    }

    [Fact]
    public void ImportFromFileRejectsOversizedFiles()
    {
        var oversized = new string('x', ConfigurationProfileExchange.MaximumDocumentBytes + 1);
        File.WriteAllText(TempFile("oversized.json"), oversized);

        var result = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("oversized.json"));
        Assert.False(result.Success);
        Assert.Null(result.Profile);
        Assert.Contains("maximum supported size", result.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ImportFromFileHandlesMissingAndInaccessiblePathsSafely()
    {
        var missing = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("missing.json"));
        Assert.False(missing.Success);
        Assert.Null(missing.Profile);
        Assert.Single(missing.Errors);
        Assert.Equal("The profile file was not found.", missing.Errors[0]);

        // A directory cannot be opened as a file; the failure must be
        // controlled, never an escaping exception.
        var directoryAsFile = ConfigurationProfileExchange.ImportProfileFromFile(_directory);
        Assert.False(directoryAsFile.Success);
        Assert.Null(directoryAsFile.Profile);
        Assert.Single(directoryAsFile.Errors);

        // Invalid path characters are also controlled.
        var invalidPath = ConfigurationProfileExchange.ImportProfileFromFile(Path.Combine(_directory, "bad\u0000name.json"));
        Assert.False(invalidPath.Success);
        Assert.Null(invalidPath.Profile);
    }

    [Fact]
    public void ImportFromFileRejectsNonJsonContentWithoutEchoingIt()
    {
        var secretBearing = "{\"ApiKey\":\"" + SyntheticSecret + "\", this is not valid json";
        File.WriteAllText(TempFile("garbage.json"), secretBearing);

        var result = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("garbage.json"));
        Assert.False(result.Success);
        Assert.All(result.Errors, error => Assert.DoesNotContain(SyntheticSecret, error, StringComparison.Ordinal));
    }

    [Fact]
    public void ImportProfileHandlesRawUnpairedUtf16InMemoryWithoutThrowing()
    {
        // Regression: JsonDocument.Parse throws ArgumentException on an
        // input string containing raw unpaired surrogate code units; the
        // import must convert that into a controlled validation failure.
        var loneSurrogate = ((char)0xD83D).ToString();
        var document = ValidDocument();

        // Raw unpaired surrogate inside a string value.
        var inValue = document.Replace("\"RoundTrip\"", "\"a" + loneSurrogate + "b\"");
        var valueResult = ConfigurationProfileExchange.ImportProfile(inValue);
        Assert.False(valueResult.Success);
        Assert.Null(valueResult.Profile);
        Assert.Contains("malformed Unicode", valueResult.Errors[0], StringComparison.Ordinal);

        // Raw unpaired surrogate inside a property name.
        var inPropertyName = document.Replace("\"Name\":", "\"Na" + loneSurrogate + "me\":");
        var nameResult = ConfigurationProfileExchange.ImportProfile(inPropertyName);
        Assert.False(nameResult.Success);
        Assert.Null(nameResult.Profile);
        Assert.Contains("malformed Unicode", nameResult.Errors[0], StringComparison.Ordinal);
    }

    // ---- Safe export file writing ----

    [Fact]
    public void ExportToFileExcludesCredentialsAndRoundTrips()
    {
        var source = CreateSyntheticProfile();
        var export = ConfigurationProfileExchange.ExportProfileToFile(source, TempFile("export.json"));
        Assert.True(export.Success, string.Join("; ", export.Errors));

        var content = File.ReadAllText(export.DestinationPath!);
        Assert.DoesNotContain(SyntheticSecret, content, StringComparison.Ordinal);

        var import = ConfigurationProfileExchange.ImportProfileFromFile(export.DestinationPath!);
        Assert.True(import.Success, string.Join("; ", import.Errors));
        Assert.Equal(0, ConfigurationComparer.Compare(source.Snapshot, import.Profile!.Snapshot).TotalDifferences);
    }

    [Fact]
    public void ExportToFileRequiresExplicitOverwriteAuthorisation()
    {
        var profile = CreateSyntheticProfile("First");
        Assert.True(ConfigurationProfileExchange.ExportProfileToFile(profile, TempFile("target.json")).Success);
        var originalContent = File.ReadAllText(TempFile("target.json"));

        // Without authorisation the existing destination is refused and its
        // content is preserved byte-for-byte.
        var refused = ConfigurationProfileExchange.ExportProfileToFile(
            CreateSyntheticProfile("Second"), TempFile("target.json"), overwriteExisting: false);
        Assert.False(refused.Success);
        Assert.Contains("overwrite authorisation", refused.Errors[0], StringComparison.Ordinal);
        Assert.Equal(originalContent, File.ReadAllText(TempFile("target.json")));

        // With explicit authorisation the destination is replaced.
        var replaced = ConfigurationProfileExchange.ExportProfileToFile(
            CreateSyntheticProfile("Second"), TempFile("target.json"), overwriteExisting: true);
        Assert.True(replaced.Success, string.Join("; ", replaced.Errors));
        var reimported = ConfigurationProfileExchange.ImportProfileFromFile(TempFile("target.json"));
        Assert.Equal("Second", reimported.Profile!.Name);
    }

    [Fact]
    public void ExportToFilePreservesTheDestinationWhenSerializationCannotProduceADocument()
    {
        File.WriteAllText(TempFile("keepme.json"), "precious existing content");

        // A profile without a configuration snapshot cannot be exported; the
        // failure is controlled and the destination keeps its content.
        var snapshotless = new ConfigurationProfile { Name = "NoSnapshot" };
        var result = ConfigurationProfileExchange.ExportProfileToFile(
            snapshotless, TempFile("keepme.json"), overwriteExisting: true);

        Assert.False(result.Success);
        Assert.Single(result.Errors);
        Assert.Equal("precious existing content", File.ReadAllText(TempFile("keepme.json")));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void ExportToFileRestrictsDestinationsToJsonFiles()
    {
        var profile = CreateSyntheticProfile();
        foreach (var extension in new[] { ".txt", ".json.bak", string.Empty })
        {
            var result = ConfigurationProfileExchange.ExportProfileToFile(profile, TempFile("target" + extension));
            Assert.False(result.Success);
            Assert.Contains(".json", result.Errors[0], StringComparison.Ordinal);
            Assert.False(File.Exists(TempFile("target" + extension)));
        }
    }

    [Fact]
    public void ExportToFileRejectsProtectedApplicationDataDestinations()
    {
        // The live settings file, the profile storage file and their atomic
        // temporary files can never be export destinations. Rejection happens
        // before any disk write, so these tests never touch real storage.
        var profile = CreateSyntheticProfile();
        string[] protectedPaths =
        [
            new SettingsStore().FilePath,
            new ConfigurationProfileStore().FilePath,
            new SettingsStore().FilePath + ".tmp",
            new ConfigurationProfileStore().FilePath + ".tmp",
        ];

        foreach (var protectedPath in protectedPaths)
        {
            var result = ConfigurationProfileExchange.ExportProfileToFile(profile, protectedPath);
            Assert.False(result.Success);
            Assert.Null(result.DestinationPath);
            Assert.NotEmpty(result.Errors);
        }
    }

    [Fact]
    public void ExportToFileLeavesNoTemporaryFilesBehindOnSuccess()
    {
        var export = ConfigurationProfileExchange.ExportProfileToFile(CreateSyntheticProfile(), TempFile("clean.json"));
        Assert.True(export.Success);
        Assert.Equal(["clean.json"], Directory.GetFiles(_directory).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal));
    }

    // ---- Safe profile persistence ----

    [Fact]
    public void LoadDetailedDistinguishesMissingValidAndCorruptStorage()
    {
        var store = new ConfigurationProfileStore(_directory);

        Assert.Equal(ProfileStoreLoadStatus.Missing, store.LoadDetailed().Status);
        Assert.Empty(store.LoadDetailed().Profiles);

        store.SaveAll([CreateSyntheticProfile("Persisted")]);
        var valid = store.LoadDetailed();
        Assert.Equal(ProfileStoreLoadStatus.Valid, valid.Status);
        Assert.Equal("Persisted", Assert.Single(valid.Profiles).Name);

        // Replace the storage with corrupt content: the load must report it
        // and the file itself must stay untouched.
        File.WriteAllText(store.FilePath, "{ this is not valid json");
        var corrupt = store.LoadDetailed();
        Assert.Equal(ProfileStoreLoadStatus.UnreadableOrCorrupt, corrupt.Status);
        Assert.Empty(corrupt.Profiles);
        Assert.Equal("{ this is not valid json", File.ReadAllText(store.FilePath));

        // The classic Load() keeps its startup fallback behaviour.
        Assert.Empty(store.Load());
    }

    [Fact]
    public void SaveAllRefusesToOverwriteCorruptStorageAndLeavesItUntouched()
    {
        var store = new ConfigurationProfileStore(_directory);
        var corrupt = "{ this is not valid json";
        File.WriteAllText(store.FilePath, corrupt);

        Assert.Throws<ProfileStorageException>(
            () => store.SaveAll([CreateSyntheticProfile("Replacement")]));

        // The damaged file is preserved for recovery, and no temporary file
        // was left behind.
        Assert.Equal(corrupt, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void SaveAllStillWritesWhenStorageIsMissingOrValid()
    {
        var store = new ConfigurationProfileStore(_directory);

        // Missing storage: the first save creates it.
        store.SaveAll([CreateSyntheticProfile("First")]);
        Assert.Equal(ProfileStoreLoadStatus.Valid, store.LoadDetailed().Status);

        // Valid storage: subsequent saves replace it as before.
        store.SaveAll([CreateSyntheticProfile("Second"), CreateSyntheticProfile("Third")]);
        var reloaded = new ConfigurationProfileStore(_directory).LoadDetailed();
        Assert.Equal(ProfileStoreLoadStatus.Valid, reloaded.Status);
        Assert.Equal(2, reloaded.Profiles.Count);
    }

    // ---- Import name guards ----

    [Fact]
    public void ImportedProfileNamesRejectDuplicatesAndTheReservedBaselineName()
    {
        var existing = new[]
        {
            CreateSyntheticProfile("Keeper"),
            new ConfigurationProfile { Name = "Verified baseline", IsProtectedBaseline = true },
        };

        Assert.Equal("Importer",
            ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable("  Importer  ", existing));

        // Case-insensitive duplicates are rejected.
        Assert.Throws<ArgumentException>(
            () => ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable("KEEPER", existing));

        // The reserved protected-baseline name can never be claimed, even in
        // a case variant, whether or not a baseline currently exists.
        Assert.Throws<ArgumentException>(
            () => ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable("verified BASELINE", existing));
        Assert.Throws<ArgumentException>(
            () => ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable(ConfigurationProfileOperations.ProtectedBaselineName, []));

        // Empty and null names are rejected by the shared name validation.
        Assert.Throws<ArgumentException>(
            () => ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable("   ", existing));
        Assert.Throws<ArgumentException>(
            () => ConfigurationProfileOperations.EnsureImportedProfileNameIsAcceptable(null, existing));
    }

    // ---- Task 9e.2a.1 corrections ----

    [Fact]
    public void NullProfileEntriesMakeStorageUnusableAndSaveAllPreservesTheDamagedFile()
    {
        var store = new ConfigurationProfileStore(_directory);
        var damaged = "[null]";
        File.WriteAllText(store.FilePath, damaged);

        // Structurally unusable storage must never be classified as valid.
        var status = store.LoadDetailed();
        Assert.Equal(ProfileStoreLoadStatus.UnreadableOrCorrupt, status.Status);
        Assert.Empty(status.Profiles);

        // The classic Load() startup fallback behaviour is preserved.
        Assert.Empty(store.Load());

        // The shared validation also protects the save path: the damaged file
        // is never silently replaced.
        var thrown = Assert.Throws<ProfileStorageException>(
            () => store.SaveAll([CreateSyntheticProfile("Replacement")]));
        Assert.IsAssignableFrom<IOException>(thrown);
        Assert.Equal(damaged, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void CorruptStorageSaveFailureMatchesTheExistingUiExceptionContract()
    {
        var store = new ConfigurationProfileStore(_directory);
        File.WriteAllText(store.FilePath, "{ this is not valid json");

        // ProfilesViewModel.Persist catches only `e is IOException or
        // UnauthorizedAccessException`; the corrupt-storage refusal must be
        // compatible with exactly that filter.
        Exception? caught = null;
        try
        {
            store.SaveAll([CreateSyntheticProfile("Replacement")]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            caught = e;
        }

        Assert.NotNull(caught);
        Assert.IsType<ProfileStorageException>(caught);
    }

    [Fact]
    public void LoadDetailedDistinguishesInaccessibleStorageFromGenuinelyMissingStorage()
    {
        // A directory occupying the storage path cannot be read: that is an
        // access failure (UnreadableOrCorrupt), not genuine absence (Missing).
        Directory.CreateDirectory(Path.Combine(_directory, "profiles.json"));
        var store = new ConfigurationProfileStore(_directory);

        Assert.Equal(ProfileStoreLoadStatus.UnreadableOrCorrupt, store.LoadDetailed().Status);
        Assert.Empty(store.Load());
    }

    [Fact]
    public void PersistImportedProfileAppendsToMissingStorageWithFreshOrdinaryIdentity()
    {
        var store = new ConfigurationProfileStore(_directory);
        Assert.False(File.Exists(store.FilePath));

        var imported = CreateSyntheticProfile("Imported");
        var result = ConfigurationProfileOperations.PersistImportedProfile(imported, store, () => true);
        Assert.True(result.Success);
        Assert.False(result.Cancelled);
        Assert.Empty(result.Errors);

        var persisted = Assert.Single(store.LoadDetailed().Profiles);
        Assert.Equal("Imported", persisted.Name);
        Assert.False(persisted.IsProtectedBaseline);
        Assert.NotEqual(imported.Id, persisted.Id); // fresh ordinary identity
        Assert.Null(persisted.Snapshot!.ApiKey); // credentials never travel
    }

    [Fact]
    public void PersistImportedProfilePreservesEveryExistingProfileAndTheProtectedBaseline()
    {
        var store = new ConfigurationProfileStore(_directory);
        var baseline = ConfigurationProfileOperations.CreateProfile(
            ConfigurationProfileOperations.ProtectedBaselineName, new InferenceServerSettings(), isProtectedBaseline: true);
        var keeper = CreateSyntheticProfile("Keeper");
        store.SaveAll([baseline, keeper]);

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () => true);
        Assert.True(result.Success, string.Join("; ", result.Errors));

        var reloaded = store.LoadDetailed().Profiles;
        Assert.Equal(3, reloaded.Count);
        Assert.Contains(reloaded, profile => profile.Name == ConfigurationProfileOperations.ProtectedBaselineName && profile.IsProtectedBaseline);
        Assert.Contains(reloaded, profile => profile.Name == "Keeper" && profile.Id == keeper.Id);
        Assert.Contains(reloaded, profile => profile.Name == "Imported" && !profile.IsProtectedBaseline);
    }

    [Fact]
    public void PersistImportedProfileWritesNothingOnCancellation()
    {
        var store = new ConfigurationProfileStore(_directory);

        // A declined confirmation produces no writes at all.
        var declined = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () => false);
        Assert.False(declined.Success);
        Assert.True(declined.Cancelled);
        Assert.Empty(declined.Errors);
        Assert.False(File.Exists(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        // A missing confirmation delegate is treated the same way.
        var missingConfirmation = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, confirmPersistence: null);
        Assert.False(missingConfirmation.Success);
        Assert.True(missingConfirmation.Cancelled);
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void PersistImportedProfileRejectsDuplicateAndReservedNamesWithoutWriting()
    {
        var store = new ConfigurationProfileStore(_directory);
        var existing = CreateSyntheticProfile("Keeper");
        store.SaveAll([existing]);

        // Case-insensitive duplicates are refused.
        var duplicate = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("KEEPER"), store, () => true);
        Assert.False(duplicate.Success);
        Assert.False(duplicate.Cancelled);
        Assert.NotEmpty(duplicate.Errors);
        Assert.All(duplicate.Errors, error => Assert.DoesNotContain(SyntheticSecret, error, StringComparison.Ordinal));

        // The reserved protected-baseline name can never be claimed.
        var reserved = ConfigurationProfileOperations.PersistImportedProfile(
            new ConfigurationProfile { Name = "verified BASELINE" }, store, () => true);
        Assert.False(reserved.Success);
        Assert.False(reserved.Cancelled);

        // Only the original profile remains: nothing was appended or overwritten.
        var persisted = Assert.Single(store.LoadDetailed().Profiles);
        Assert.Equal("Keeper", persisted.Name);
        Assert.Equal(existing.Id, persisted.Id);
    }

    [Fact]
    public void PersistImportedProfileRefusesCorruptStorageAndPreservesIt()
    {
        var store = new ConfigurationProfileStore(_directory);
        var corrupt = "[null]";
        File.WriteAllText(store.FilePath, corrupt);

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () => true);
        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.NotEmpty(result.Errors);

        // The damaged file is left byte-for-byte unchanged.
        Assert.Equal(corrupt, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void PersistImportedProfileStripsCredentialsAndKeepsAnIndependentSnapshot()
    {
        var store = new ConfigurationProfileStore(_directory);
        var imported = new ConfigurationProfile
        {
            Name = "Imported",
            Snapshot = new InferenceServerSettings
            {
                ApiKey = SyntheticSecret,
                ApiPort = 1234,
            },
        };

        var result = ConfigurationProfileOperations.PersistImportedProfile(imported, store, () => true);
        Assert.True(result.Success, string.Join("; ", result.Errors));

        var persisted = Assert.Single(store.LoadDetailed().Profiles);
        Assert.Null(persisted.Snapshot!.ApiKey); // credential excluded
        Assert.Equal(1234, persisted.Snapshot.ApiPort);
        Assert.DoesNotContain(SyntheticSecret, File.ReadAllText(store.FilePath), StringComparison.Ordinal);

        // The persisted snapshot is independent of the caller's object.
        persisted.Snapshot.ApiPort = 9999;
        Assert.Equal(1234, imported.Snapshot!.ApiPort);
    }

    [Fact]
    public void ExportToFileRejectsOversizedDocumentsBeforeTouchingAnyFile()
    {
        // A profile whose document exceeds the same UTF-8 limit import
        // enforces must fail with a controlled error, before any file is
        // created or replaced — even with overwrite authorised.
        var oversized = new ConfigurationProfile
        {
            Name = "Oversized",
            Snapshot = new InferenceServerSettings
            {
                LlamaServerPath = new string('x', ConfigurationProfileExchange.MaximumDocumentBytes),
            },
        };
        File.WriteAllText(TempFile("keep.json"), "existing content");

        var refused = ConfigurationProfileExchange.ExportProfileToFile(
            oversized, TempFile("keep.json"), overwriteExisting: true);
        Assert.False(refused.Success);
        Assert.Contains("maximum supported size", refused.Errors[0], StringComparison.Ordinal);
        Assert.Null(refused.DestinationPath);

        // The existing destination is preserved byte-for-byte and no partial
        // or temporary output was created.
        Assert.Equal("existing content", File.ReadAllText(TempFile("keep.json")));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        var fresh = ConfigurationProfileExchange.ExportProfileToFile(oversized, TempFile("fresh.json"));
        Assert.False(fresh.Success);
        Assert.False(File.Exists(TempFile("fresh.json")));
        Assert.Equal(["keep.json"], Directory.GetFiles(_directory).Select(Path.GetFileName));
    }

    [Fact]
    public void ExportToFileProtectsInjectedSyntheticDestinationsEvenWhenOverwriteIsAuthorised()
    {
        // Explicit overwrite authorisation must never bypass the protected
        // destination check, even for isolated synthetic paths.
        var protectedTarget = TempFile("synthetic-settings.json");
        File.WriteAllText(protectedTarget, "precious protected content");

        var profile = CreateSyntheticProfile("Exporter");
        var refused = ConfigurationProfileExchange.ExportProfileToFile(
            profile, protectedTarget, overwriteExisting: true,
            additionalProtectedDestinations: [protectedTarget]);
        Assert.False(refused.Success);
        Assert.Equal("precious protected content", File.ReadAllText(protectedTarget));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));

        // An unprotected destination in the same directory is unaffected.
        var allowed = ConfigurationProfileExchange.ExportProfileToFile(
            profile, TempFile("other.json"), overwriteExisting: true,
            additionalProtectedDestinations: [protectedTarget]);
        Assert.True(allowed.Success, string.Join("; ", allowed.Errors));
    }

    // ---- Task 9e.2a.2 corrections ----

    private static ConfigurationProfile CreateBaselineProfile() =>
        ConfigurationProfileOperations.CreateProfile(
            ConfigurationProfileOperations.ProtectedBaselineName,
            new InferenceServerSettings(),
            isProtectedBaseline: true);

    [Fact]
    public void PersistImportedProfilePreservesAProtectedBaselineAddedDuringConfirmation()
    {
        var store = new ConfigurationProfileStore(_directory);
        var duringConfirmation = false;

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () =>
            {
                // The user saves a protected baseline while confirming.
                new ConfigurationProfileStore(_directory)
                    .SaveAll([CreateBaselineProfile()]);
                duringConfirmation = true;
                return true;
            });

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.True(duringConfirmation);

        var profiles = store.LoadDetailed().Profiles;
        Assert.Equal(2, profiles.Count);
        Assert.Contains(profiles, profile => profile.Name == ConfigurationProfileOperations.ProtectedBaselineName && profile.IsProtectedBaseline);
        Assert.Contains(profiles, profile => profile.Name == "Imported" && !profile.IsProtectedBaseline);
    }

    [Fact]
    public void PersistImportedProfilePreservesAnOrdinaryProfileAddedDuringConfirmation()
    {
        var store = new ConfigurationProfileStore(_directory);
        var concurrent = CreateSyntheticProfile("Concurrent");

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () =>
            {
                // An ordinary profile is added while confirming; the import
                // must append to the latest contents, never replace them.
                new ConfigurationProfileStore(_directory)
                    .SaveAll([CreateSyntheticProfile("Existing"), concurrent]);
                return true;
            });

        Assert.True(result.Success, string.Join("; ", result.Errors));

        var profiles = store.LoadDetailed().Profiles;
        Assert.Equal(3, profiles.Count);
        Assert.Contains(profiles, profile => profile.Name == "Concurrent" && profile.Id == concurrent.Id);
        Assert.Contains(profiles, profile => profile.Name == "Existing");
        Assert.Contains(profiles, profile => profile.Name == "Imported");
    }

    [Fact]
    public void PersistImportedProfileRefusesADuplicateNameIntroducedDuringConfirmation()
    {
        var store = new ConfigurationProfileStore(_directory);
        var keeper = CreateSyntheticProfile("Keeper");
        store.SaveAll([keeper]);
        var originalContent = File.ReadAllText(store.FilePath);

        // Pre-confirmation the name is unique; a profile with the same name
        // (case-insensitively) is saved during confirmation.
        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Clash"), store, () =>
            {
                new ConfigurationProfileStore(_directory)
                    .SaveAll([keeper, CreateSyntheticProfile("Clash")]);
                return true;
            });

        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.NotEmpty(result.Errors);

        // The file holds exactly the profiles saved during confirmation; the
        // conflicting import appended nothing and overwrote nothing.
        var profiles = store.LoadDetailed().Profiles;
        Assert.Equal(2, profiles.Count);
        Assert.Contains(profiles, profile => profile.Name == "Clash");
        Assert.DoesNotContain(profiles, profile => profile.Name == "Imported");

        // The SaveAll replacement contract is unchanged: the file differs from
        // the pre-confirmation content only because the confirmation callback
        // itself saved during it — the import path never wrote.
        Assert.NotEqual(originalContent, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void PersistImportedProfileRefusesStorageCorruptedDuringConfirmation()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([CreateSyntheticProfile("Keeper")]);
        var corrupt = "[null]";

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("Imported"), store, () =>
            {
                // Storage becomes corrupt while confirming.
                File.WriteAllText(store.FilePath, corrupt);
                return true;
            });

        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.NotEmpty(result.Errors);

        // The damaged file is preserved byte-for-byte for recovery.
        Assert.Equal(corrupt, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void PersistImportedProfileRejectsANullSnapshotWithoutAnyWrite()
    {
        var store = new ConfigurationProfileStore(_directory);
        var confirmationRequested = false;

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            new ConfigurationProfile { Name = "NoSnapshot" }, store, () =>
            {
                confirmationRequested = true;
                return true;
            });

        Assert.False(result.Success);
        Assert.False(result.Cancelled);
        Assert.NotEmpty(result.Errors);
        Assert.DoesNotContain(SyntheticSecret, string.Join("; ", result.Errors), StringComparison.Ordinal);

        // The unusable profile is rejected before any confirmation prompt and
        // without touching storage at all.
        Assert.False(confirmationRequested);
        Assert.False(File.Exists(store.FilePath));
        Assert.Empty(Directory.GetFiles(_directory, "*"));
    }

    [Fact]
    public void PersistImportedProfileDuplicateNameErrorsDoNotEchoImportedContent()
    {
        var store = new ConfigurationProfileStore(_directory);
        store.SaveAll([CreateSyntheticProfile("Keeper")]);

        var result = ConfigurationProfileOperations.PersistImportedProfile(
            CreateSyntheticProfile("KEEPER"), store, () => true);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);

        // Conflict messages are fixed and descriptive: they never echo the
        // imported name, the imported document or any credential value.
        foreach (var error in result.Errors)
        {
            Assert.DoesNotContain("KEEPER", error, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Keeper", error, StringComparison.Ordinal);
            Assert.DoesNotContain(SyntheticSecret, error, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Name\"", error, StringComparison.Ordinal);
        }
    }

    // ---- Task 9e.2b.4: controlled Linux export destination selection ----

    private string NewSubfolder(string name)
    {
        var path = Path.Combine(_directory, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void ResolveExportDestinationConstructsTheExactDestinationWithoutTouchingDisk()
    {
        var folder = NewSubfolder("exports");

        var destination = ConfigurationProfileExchange.ResolveExportDestination(folder, "My Profile.json");

        Assert.Equal(Path.GetFullPath(Path.Combine(folder, "My Profile.json")), destination, ignoreCase: true);

        // Opening/validation never creates anything on disk.
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void ResolveExportDestinationAcceptsAnExistingFileNameWithoutModifyingIt()
    {
        var folder = NewSubfolder("exports");
        var existing = Path.Combine(folder, "already-here.json");
        File.WriteAllText(existing, "sentinel content");

        var destination = ConfigurationProfileExchange.ResolveExportDestination(folder, "already-here.json");

        Assert.Equal(Path.GetFullPath(existing), destination, ignoreCase: true);

        // Resolution alone never writes: the overwrite decision stays with the
        // view model's confirmation and the Core export protections.
        Assert.Equal("sentinel content", File.ReadAllText(existing));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public void ResolveExportDestinationRejectsEmptyOrWhitespaceFileNames()
    {
        var folder = NewSubfolder("exports");

        foreach (var name in new string?[] { null, string.Empty, "   " })
        {
            Assert.Throws<ArgumentException>(() => ConfigurationProfileExchange.ResolveExportDestination(folder, name));
        }

        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void ResolveExportDestinationRequiresOrAppendsTheJsonExtension()
    {
        var folder = NewSubfolder("exports");

        // A missing extension is appended automatically.
        Assert.Equal(
            Path.GetFullPath(Path.Combine(folder, "notes.json")),
            ConfigurationProfileExchange.ResolveExportDestination(folder, "notes"),
            ignoreCase: true);

        // An explicit non-.json extension is rejected with clear guidance
        // (9e.2b.5 clarification): only a missing extension is appended.
        Assert.Throws<ArgumentException>(() =>
            ConfigurationProfileExchange.ResolveExportDestination(folder, "notes.txt"));

        // A name consisting solely of the .json extension is rejected.
        Assert.Throws<ArgumentException>(() =>
            ConfigurationProfileExchange.ResolveExportDestination(folder, ".json"));
    }

    [Fact]
    public void ResolveExportDestinationRejectsPathsSeparatorsAndTraversal()
    {
        var folder = NewSubfolder("exports");

        foreach (var name in new[] { "/tmp/evil.json", "..\\..\\evil.json", "../evil.json", "..", ".", @"C:\evil.json", "a/b.json", "a\\b.json" })
        {
            Assert.Throws<ArgumentException>(() => ConfigurationProfileExchange.ResolveExportDestination(folder, name));
        }

        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void ResolveExportDestinationPreservesSpacesUnicodeHashAndLiteralPercent()
    {
        var folder = NewSubfolder("exports");

        var destination = ConfigurationProfileExchange.ResolveExportDestination(
            folder, "mon profil été #100% 20.json");

        Assert.Equal(
            Path.GetFullPath(Path.Combine(folder, "mon profil été #100% 20.json")),
            destination,
            ignoreCase: true);

        // Nothing was percent-decoded or otherwise mangled: the resolved path
        // ends with the exact user-entered name.
        Assert.Equal("mon profil été #100% 20.json", Path.GetFileName(destination));
    }

    [Fact]
    public void ResolveExportDestinationRejectsInvalidFileNameCharacters()
    {
        var folder = NewSubfolder("exports");
        var invalidProbe = new string(Path.GetInvalidFileNameChars().Where(character => character != '\0').ToArray());
        Assert.NotEmpty(invalidProbe);

        Assert.Throws<ArgumentException>(() =>
            ConfigurationProfileExchange.ResolveExportDestination(folder, "bad" + invalidProbe[0] + ".json"));
    }

    [Fact]
    public void ResolveExportDestinationRejectsAMissingFolder()
    {
        var missing = Path.Combine(_directory, "does-not-exist");

        Assert.Throws<ArgumentException>(() =>
            ConfigurationProfileExchange.ResolveExportDestination(missing, "profile.json"));
        Assert.Throws<ArgumentException>(() =>
            ConfigurationProfileExchange.ResolveExportDestination(null, "profile.json"));
    }

    [Fact]
    public void ResolveExportDestinationRoundTripsAnExportThroughTheResolvedPath()
    {
        var folder = NewSubfolder("exports");
        var destination = ConfigurationProfileExchange.ResolveExportDestination(folder, "round trip.json");

        var export = ConfigurationProfileExchange.ExportProfileToFile(CreateSyntheticProfile("RoundTrip"), destination);
        Assert.True(export.Success, string.Join("; ", export.Errors));
        Assert.Equal(destination, export.DestinationPath, ignoreCase: true);

        var import = ConfigurationProfileExchange.ImportProfileFromFile(destination);
        Assert.True(import.Success, string.Join("; ", import.Errors));
        Assert.Equal("RoundTrip", import.Profile!.Name);

        // The existing overwrite protection still applies to the resolved path.
        var refused = ConfigurationProfileExchange.ExportProfileToFile(CreateSyntheticProfile("Other"), destination);
        Assert.False(refused.Success);
        Assert.Equal("RoundTrip", ConfigurationProfileExchange.ImportProfileFromFile(destination).Profile!.Name);
    }
}