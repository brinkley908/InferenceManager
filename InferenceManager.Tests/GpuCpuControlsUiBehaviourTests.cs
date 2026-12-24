using System.Globalization;
using System.Reflection;
using System.Text;
using Avalonia.Controls;
using Avalonia.Data;
using InferenceManager.Core;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;

namespace InferenceManager.Tests;

/// <summary>
/// Regression coverage for the Task 9f.4 GPU offload layers and CPU thread
/// pool size controls. Tests drive the production ConfigurationViewModel,
/// synthetic GGUF fixtures and isolated temporary storage only; no model is
/// ever loaded, no inference lifecycle action is performed and nothing is
/// written outside the test's own directory.
/// </summary>
public sealed class GpuCpuControlsUiBehaviourTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerGpuCpuUi-" + Guid.NewGuid().ToString("N"));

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

    private string FilePath(string name)
    {
        Directory.CreateDirectory(_directory);
        return Path.Combine(_directory, name);
    }

    private AppServices CreateServices() => new(new SettingsStore(_directory));

    private static void WriteUInt64(BinaryWriter writer, ulong value)
    {
        writer.Write((uint)(value & 0xFFFFFFFFUL));
        writer.Write((uint)(value >> 32));
    }

    private static void WriteStringPayload(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUInt64(writer, (ulong)bytes.Length);
        writer.Write(bytes);
    }

    /// <summary>
    /// Writes a structurally valid synthetic GGUF v3 file whose metadata
    /// declares general.architecture and, optionally, a valid block count.
    /// </summary>
    private string WriteGguf(string name, string architecture, int? blockCount)
    {
        var path = FilePath(name);
        Directory.CreateDirectory(_directory);

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        writer.Write(0x46554747u); // magic "GGUF"
        writer.Write(3u);          // format version
        WriteUInt64(writer, 0);    // tensor count (unused by the reader)

        var entries = blockCount is { } count
            ? new (string Key, uint Type, Action<BinaryWriter> Payload)[]
            {
                ("general.architecture", 8, writer => WriteStringPayload(writer, architecture)),
                (architecture + ".block_count", 4, writer => writer.Write((uint)count)),
            }
            : new (string Key, uint Type, Action<BinaryWriter> Payload)[]
            {
                ("general.architecture", 8, writer => WriteStringPayload(writer, architecture)),
            };

        WriteUInt64(writer, (ulong)entries.Length);
        foreach (var (key, type, payload) in entries)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            WriteUInt64(writer, (ulong)keyBytes.Length);
            writer.Write(keyBytes);
            writer.Write(type);
            payload(writer);
        }

        return path;
    }

    private static HardwareSnapshot SnapshotWithProcessorCount(int? count) =>
        new() { Inventory = new HostInventory { LogicalProcessorCount = count } };

    // ---- Automatic initialisation ----

    [Fact]
    public void AutomaticInitialisationPresentsAutoAndOmitsBothArguments()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Null(configuration.CpuThreads);
        Assert.DoesNotContain("--gpu-layers", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("--threads", configuration.LaunchCommandPreview, StringComparison.Ordinal);

        // Initialisation must never create an unsaved-change state.
        Assert.Equal(string.Empty, configuration.StatusText);
    }

    [Fact]
    public void InitialisationDoesNotCreateSpuriousDirtyState()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        // Programmatic range updates and slider display synchronisation during
        // load must not raise the unsaved-change indicator.
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));
        Assert.Equal(string.Empty, configuration.StatusText);

        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Null(configuration.CpuThreads);
    }

    // ---- Explicit saved values ----

    [Fact]
    public void ExplicitSavedValuesLoadIntoControlsAndLaunchPreview()
    {
        var services = CreateServices();
        services.Settings.GpuOffloadLayers = 16;
        services.Settings.CpuThreads = 4;

        var configuration = new ConfigurationViewModel(services);

        Assert.Equal(16, configuration.GpuOffloadLayers);
        Assert.Equal(4, configuration.CpuThreads);
        Assert.Contains("--gpu-layers 16", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("--threads 4", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplicitGpuZeroIsAValidManualSetting()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 0;

        Assert.Equal(0, configuration.GpuOffloadLayers);
        Assert.Equal(0, services.Settings.GpuOffloadLayers);
        Assert.Contains("--gpu-layers 0", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    // ---- Numeric and slider synchronisation ----

    [Fact]
    public void AboveRangeNumericValueIsPreservedWhileSliderShowsBoundedRange()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);

        // Typed GPU value above the slider maximum: authoritative value wins.
        configuration.GpuOffloadLayers = 60;
        Assert.Equal(60, configuration.GpuOffloadLayers);
        Assert.Equal(40, configuration.GpuOffloadSliderMaximum);
        Assert.Equal(40, configuration.GpuOffloadSliderValue);
        Assert.Contains("--gpu-layers 60", configuration.LaunchCommandPreview, StringComparison.Ordinal);

        // Typed CPU value above the detected logical processor count.
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));
        configuration.CpuThreads = 24;
        Assert.Equal(24, configuration.CpuThreads);
        Assert.Equal(16, configuration.CpuThreadsSliderMaximum);
        Assert.Equal(16, configuration.CpuThreadsSliderValue);
        Assert.Contains("--threads 24", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void SliderMovementAfterAboveRangeValueEstablishesNewManualValue()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 60;
        Assert.Equal(40, configuration.GpuOffloadSliderValue);

        // A user slider movement replaces the authoritative value exactly.
        configuration.GpuOffloadSliderValue = 32;
        Assert.Equal(32, configuration.GpuOffloadLayers);
        Assert.Contains("--gpu-layers 32", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgrammaticRangeChangeDoesNotClampAboveRangeValue()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("large.gguf", "llama", 48);
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 60;

        // Switching to a model with a smaller block count shrinks the slider
        // range but never silently clamps the configured value.
        services.Settings.SelectedModelPath = WriteGguf("small.gguf", "llama", 24);
        Assert.Equal(60, configuration.GpuOffloadLayers);
        Assert.Equal(24, configuration.GpuOffloadSliderMaximum);
        Assert.Equal(24, configuration.GpuOffloadSliderValue);
        Assert.Contains("--gpu-layers 60", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoStateIsNeverReplacedByProgrammaticRangeUpdates()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(8));
        configuration.RefreshGpuOffloadRange(32);

        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Null(configuration.CpuThreads);
        Assert.Equal(string.Empty, configuration.StatusText);
    }

    // ---- Model changes ----

    [Fact]
    public void ModelChangeRaisesAndLowersSliderMaximum()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("large.gguf", "llama", 48);
        var configuration = new ConfigurationViewModel(services);

        Assert.True(configuration.IsGpuOffloadSliderEnabled);
        Assert.Equal(48, configuration.GpuOffloadSliderMaximum);

        services.Settings.SelectedModelPath = WriteGguf("small.gguf", "llama", 12);
        Assert.Equal(12, configuration.GpuOffloadSliderMaximum);

        // No block count in the metadata disables the slider without
        // discarding any configured value.
        services.Settings.SelectedModelPath = WriteGguf("no-count.gguf", "llama", null);
        Assert.False(configuration.IsGpuOffloadSliderEnabled);
        Assert.Equal(0, configuration.GpuOffloadSliderMaximum);

        services.Settings.SelectedModelPath = WriteGguf("large.gguf", "llama", 48);
        Assert.True(configuration.IsGpuOffloadSliderEnabled);
        Assert.Equal(48, configuration.GpuOffloadSliderMaximum);
    }

    [Fact]
    public void MissingModelMetadataDisablesSliderButKeepsNumericEntryAvailable()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = FilePath("does-not-exist.gguf");
        var configuration = new ConfigurationViewModel(services);

        Assert.False(configuration.IsGpuOffloadSliderEnabled);

        // Numeric entry remains available and the value is preserved exactly;
        // no layer count is ever invented.
        configuration.GpuOffloadLayers = 100;
        Assert.Equal(100, configuration.GpuOffloadLayers);
        Assert.Contains("--gpu-layers 100", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("model layer range is unavailable", configuration.GpuOffloadSourceText, StringComparison.OrdinalIgnoreCase);
    }

    // ---- Hardware changes ----

    [Fact]
    public void HardwareCountChangesRefreshSliderRangeAndPreserveValues()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(8));
        Assert.True(configuration.IsCpuThreadsSliderEnabled);
        Assert.Equal(8, configuration.CpuThreadsSliderMaximum);

        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));
        Assert.Equal(16, configuration.CpuThreadsSliderMaximum);

        // Explicit values are preserved when the count changes.
        configuration.CpuThreads = 24;
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(4));
        Assert.Equal(24, configuration.CpuThreads);
        Assert.Equal(4, configuration.CpuThreadsSliderMaximum);
        Assert.Equal(4, configuration.CpuThreadsSliderValue);
    }

    [Fact]
    public void CpuInventoryWithoutGpusStillProvidesThreadRange()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        // No GPUs at all: CPU availability must still be processed.
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));

        Assert.True(configuration.IsCpuThreadsSliderEnabled);
        Assert.Equal(16, configuration.CpuThreadsSliderMaximum);
        Assert.Empty(configuration.MonitoringGpuRows);
    }

    [Fact]
    public void MissingHardwareInformationDisablesCpuSliderOnly()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        Assert.False(configuration.IsCpuThreadsSliderEnabled);
        Assert.False(configuration.IsGpuOffloadSliderEnabled);

        // Numeric entry remains available with no hardware information.
        configuration.CpuThreads = 12;
        Assert.Equal(12, configuration.CpuThreads);
        Assert.Contains("--threads 12", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("processor count is unavailable", configuration.CpuThreadsSourceText, StringComparison.OrdinalIgnoreCase);
    }

    // ---- Reset to Auto ----

    [Fact]
    public void ResetGpuOffloadToAutoLeavesCpuThreadsUnchanged()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 20;
        configuration.CpuThreads = 6;
        configuration.StatusText = string.Empty;

        configuration.ResetGpuOffloadToAutoCommand.Execute(null);

        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Equal(6, configuration.CpuThreads);
        Assert.DoesNotContain("--gpu-layers", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("--threads 6", configuration.LaunchCommandPreview, StringComparison.Ordinal);

        // Reset participates in normal unsaved-change behaviour; nothing is
        // saved automatically.
        Assert.Equal("Unsaved changes", configuration.StatusText);
    }

    [Fact]
    public void ResetCpuThreadsToAutoLeavesGpuOffloadUnchanged()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 20;
        configuration.CpuThreads = 6;
        configuration.StatusText = string.Empty;

        configuration.ResetCpuThreadsToAutoCommand.Execute(null);

        Assert.Null(configuration.CpuThreads);
        Assert.Equal(20, configuration.GpuOffloadLayers);
        Assert.Contains("--gpu-layers 20", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("--threads", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Equal("Unsaved changes", configuration.StatusText);
    }

    [Fact]
    public void ResettingAnAlreadyAutomaticValueChangesNothing()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);
        configuration.StatusText = string.Empty;

        configuration.ResetGpuOffloadToAutoCommand.Execute(null);
        configuration.ResetCpuThreadsToAutoCommand.Execute(null);

        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Null(configuration.CpuThreads);
        Assert.Equal(string.Empty, configuration.StatusText);
    }

    // ---- Persistence ----

    [Fact]
    public void ConfiguredValuesPersistThroughSettingsStore()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 36;
        configuration.CpuThreads = 12;
        configuration.SaveCommand.Execute(null);

        var reloaded = new SettingsStore(_directory).Load();
        Assert.Equal(36, reloaded.GpuOffloadLayers);
        Assert.Equal(12, reloaded.CpuThreads);

        // A fresh view model presents the persisted values.
        var reopened = new ConfigurationViewModel(new AppServices(new SettingsStore(_directory)));
        Assert.Equal(36, reopened.GpuOffloadLayers);
        Assert.Equal(12, reopened.CpuThreads);
    }

    // ---- Profile integration ----

    [Fact]
    public void ProfileApplicationRefreshesControlsAndOlderProfileRestoresAuto()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        var withOverrides = ConfigurationProfileOperations.CreateProfile(
            "With overrides", new InferenceServerSettings { GpuOffloadLayers = 28, CpuThreads = 8 }, isProtectedBaseline: false);
        var withoutOverrides = ConfigurationProfileOperations.CreateProfile(
            "Automatic", new InferenceServerSettings(), isProtectedBaseline: false);

        ConfigurationProfileOperations.ApplyToLiveSettings(withOverrides.Snapshot!, services.Settings);
        Assert.Equal(28, configuration.GpuOffloadLayers);
        Assert.Equal(8, configuration.CpuThreads);
        Assert.Contains("--gpu-layers 28", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("--threads 8", configuration.LaunchCommandPreview, StringComparison.Ordinal);

        // Applying an older profile without these overrides restores Auto.
        ConfigurationProfileOperations.ApplyToLiveSettings(withoutOverrides.Snapshot!, services.Settings);
        Assert.Null(configuration.GpuOffloadLayers);
        Assert.Null(configuration.CpuThreads);
        Assert.DoesNotContain("--gpu-layers", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.DoesNotContain("--threads", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void ProtectedBaselineApplicationRefreshesControls()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        var baseline = ConfigurationProfileOperations.CreateProfile(
            "Verified baseline", new InferenceServerSettings { GpuOffloadLayers = 0, CpuThreads = 1 }, isProtectedBaseline: true);

        ConfigurationProfileOperations.ApplyToLiveSettings(baseline.Snapshot!, services.Settings);

        Assert.Equal(0, configuration.GpuOffloadLayers);
        Assert.Equal(1, configuration.CpuThreads);
        Assert.Contains("--gpu-layers 0", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Contains("--threads 1", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    // ---- Isolation guarantees ----

    [Fact]
    public void ControlChangesLeaveUnrelatedConfigurationUntouched()
    {
        var services = CreateServices();
        services.Settings.ContextSize = 4096;
        services.Settings.ApiPort = 1234;
        services.Settings.AutoFit = true;

        var configuration = new ConfigurationViewModel(services);
        configuration.GpuOffloadLayers = 10;
        configuration.CpuThreads = 2;

        Assert.Equal(4096, services.Settings.ContextSize);
        Assert.Equal(1234, services.Settings.ApiPort);
        Assert.True(services.Settings.AutoFit);
        Assert.Equal(string.Empty, services.Settings.SplitMode ?? string.Empty);
    }

    [Fact]
    public void ControlChangesNeverTriggerRuntimeLifecycleActions()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        configuration.GpuOffloadLayers = 10;
        configuration.CpuThreads = 2;
        configuration.ResetGpuOffloadToAutoCommand.Execute(null);
        configuration.ResetCpuThreadsToAutoCommand.Execute(null);
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));

        // No control interaction may start, stop or restart inference.
        Assert.Equal(ServerState.Stopped, services.ServerController.State);
    }

    // ---- 9f.4a: whole-number operation, numeric validation, CPU initialisation ----

    [Fact]
    public void SuccessiveFractionalSliderPositionsRoundingToTheSameIntegerEndAtWholeNumberDisplay()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));

        // Atlas reproduction: the CPU slider receives 2.1 followed by 2.4.
        configuration.CpuThreadsSliderValue = 2.1;
        Assert.Equal(2, configuration.CpuThreads);
        configuration.CpuThreadsSliderValue = 2.4;
        Assert.Equal(2, configuration.CpuThreads);
        Assert.Equal(2.0, configuration.CpuThreadsSliderValue);

        // Atlas reproduction: the GPU slider receives 4.1 followed by 4.3.
        configuration.GpuOffloadSliderValue = 4.1;
        Assert.Equal(4, configuration.GpuOffloadLayers);
        configuration.GpuOffloadSliderValue = 4.3;
        Assert.Equal(4, configuration.GpuOffloadLayers);
        Assert.Equal(4.0, configuration.GpuOffloadSliderValue);
    }

    [Fact]
    public void WholeNumberSliderPositionsEstablishWholeNumberAuthoritativeValues()
    {
        var services = CreateServices();
        services.Settings.SelectedModelPath = WriteGguf("model.gguf", "llama", 40);
        var configuration = new ConfigurationViewModel(services);
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));

        configuration.GpuOffloadSliderValue = 32;
        Assert.Equal(32, configuration.GpuOffloadLayers);
        Assert.Equal(32.0, configuration.GpuOffloadSliderValue);
        Assert.Contains("--gpu-layers 32", configuration.LaunchCommandPreview, StringComparison.Ordinal);

        configuration.CpuThreadsSliderValue = 8;
        Assert.Equal(8, configuration.CpuThreads);
        Assert.Equal(8.0, configuration.CpuThreadsSliderValue);
        Assert.Contains("--threads 8", configuration.LaunchCommandPreview, StringComparison.Ordinal);
    }

    [Fact]
    public void FractionalNumericEntryIsRejectedAndTheLastValidValueIsPreserved()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        // Drives the actual Avalonia control with the production XAML settings
        // (ParsingNumberStyle=Integer, Increment=1) and the real binding path.
        var input = new NumericUpDown
        {
            Minimum = 1,
            Increment = 1m,
            ParsingNumberStyle = NumberStyles.Integer,
            DataContext = configuration,
        };

        // A detached control is never initialised headlessly, and NumericUpDown
        // only converts typed text to a value once IsInitialized is set (it is
        // set automatically when the control attaches to a visual tree, which
        // requires a windowing platform). Invoke the same protected
        // initialisation hook so this test exercises the real conversion path.
        typeof(Avalonia.StyledElement)
            .GetMethod("InitializeIfNeeded", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(input, null);
        Assert.True(input.IsInitialized);

        input.Bind(NumericUpDown.ValueProperty, new Binding(nameof(ConfigurationViewModel.CpuThreads)));

        input.Text = "6";
        Assert.Equal(6, configuration.CpuThreads);

        // Fractional entry must be rejected, never silently rounded into 3.
        input.Text = "2.6";
        Assert.Equal(6, configuration.CpuThreads);
        Assert.Equal(6m, input.Value);

        // An above-range whole number is still accepted exactly.
        input.Text = "24";
        Assert.Equal(24, configuration.CpuThreads);

        // Empty entry restores engine-managed automatic selection.
        input.Text = string.Empty;
        Assert.Null(configuration.CpuThreads);
    }

    [Fact]
    public void InitialCpuAutoPresentationIsCoherentWithoutHardware()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        Assert.Null(configuration.CpuThreads);
        Assert.StartsWith("Auto", configuration.CpuThreadsSourceText, StringComparison.Ordinal);
        Assert.False(configuration.IsCpuThreadsSliderEnabled);
        Assert.True(configuration.CpuThreadsSliderMaximum >= 1);
        Assert.InRange(configuration.CpuThreadsSliderValue, 1.0, configuration.CpuThreadsSliderMaximum);
        Assert.DoesNotContain("--threads", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.Equal(string.Empty, configuration.StatusText);
    }

    [Fact]
    public void InitialCpuManualPresentationIsCoherentWithoutHardware()
    {
        var services = CreateServices();
        services.Settings.CpuThreads = 8;
        var configuration = new ConfigurationViewModel(services);

        Assert.Equal(8, configuration.CpuThreads);
        Assert.StartsWith("Manual override", configuration.CpuThreadsSourceText, StringComparison.Ordinal);
        Assert.Contains("--threads 8", configuration.LaunchCommandPreview, StringComparison.Ordinal);
        Assert.False(configuration.IsCpuThreadsSliderEnabled);
        Assert.True(configuration.CpuThreadsSliderMaximum >= 1);
        Assert.InRange(configuration.CpuThreadsSliderValue, 1.0, configuration.CpuThreadsSliderMaximum);
    }

    [Fact]
    public void HardwareAvailabilityTransitionsKeepCpuRangeCoherent()
    {
        var services = CreateServices();
        var configuration = new ConfigurationViewModel(services);

        // Before the first snapshot the disabled range must already be valid.
        Assert.True(configuration.CpuThreadsSliderMaximum >= 1);
        Assert.InRange(configuration.CpuThreadsSliderValue, 1.0, configuration.CpuThreadsSliderMaximum);

        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(16));
        Assert.True(configuration.IsCpuThreadsSliderEnabled);
        Assert.Equal(16, configuration.CpuThreadsSliderMaximum);

        configuration.CpuThreads = 24;
        Assert.Equal(24, configuration.CpuThreads);

        // Hardware becomes unavailable again: the range stays valid and the
        // explicit value is preserved.
        configuration.RegisterDiscoveredHardware(SnapshotWithProcessorCount(null));
        Assert.False(configuration.IsCpuThreadsSliderEnabled);
        Assert.Equal(1, configuration.CpuThreadsSliderMaximum);
        Assert.Equal(24, configuration.CpuThreads);
        Assert.InRange(configuration.CpuThreadsSliderValue, 1.0, configuration.CpuThreadsSliderMaximum);
    }
}