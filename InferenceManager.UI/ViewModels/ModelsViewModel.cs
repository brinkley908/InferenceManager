using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Discovers existing GGUF model files from configurable directories and
/// supports manual model selection. Models are never downloaded or copied.
/// </summary>
public sealed partial class ModelsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ModelsViewModel(AppServices services)
    {
        _services = services;
        _searchDirectoriesText = string.Join('\n', _services.Settings.ModelSearchDirectories);
        // Native Linux always uses real file-system discovery; the simulated
        // catalogue exists only for Windows development.
        _useMockModels = _services.Settings.UseMockModels && ModelDiscoveryFactory.SimulatedDiscoveryAllowed;
        UpdateSelectionStatus();
        _services.Settings.PropertyChanged += OnSettingsPropertyChanged;
    }

    /// <summary>
    /// Keeps this page synchronised with the shared settings instance so that
    /// changes made on other pages (for example the Configuration page's model
    /// search directories) are reflected immediately.
    /// </summary>
    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InferenceServerSettings.ModelSearchDirectories))
        {
            SearchDirectoriesText = string.Join('\n', _services.Settings.ModelSearchDirectories);
        }
        else if (e.PropertyName is nameof(InferenceServerSettings.SelectedModelPath))
        {
            // A profile application or another page changed the configured model:
            // restore the exact saved path in the list when it is among the
            // discovered files, but never substitute a different model.
            RestoreSelectionFromSettings();
            UpdateSelectionStatus();
        }
    }

    public ObservableCollection<GGUFModelInfo> DiscoveredModels { get; } = new();

    /// <summary>
    /// True when the simulated mock catalogue may be used on this platform.
    /// The Models page hides the mock toggle entirely on native Linux.
    /// </summary>
    public bool IsMockToggleVisible => ModelDiscoveryFactory.SimulatedDiscoveryAllowed;

    [ObservableProperty]
    private string _searchDirectoriesText = string.Empty;

    [ObservableProperty]
    private bool _useMockModels;

    [ObservableProperty]
    private GGUFModelInfo? _selectedModel;

    [ObservableProperty]
    private string _selectionStatusText = string.Empty;

    [RelayCommand]
    private void DiscoverModels()
    {
        var directories = SearchDirectoriesText
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

        _services.Settings.ModelSearchDirectories = directories;

        // The simulated catalogue is only an allowed discovery source where it
        // is supported (Windows development); native Linux always scans the
        // file system, regardless of any stale persisted preference.
        var allowSimulated = ModelDiscoveryFactory.SimulatedDiscoveryAllowed;
        _services.Settings.UseMockModels = UseMockModels && allowSimulated;

        var discovery = ModelDiscoveryFactory.Create(UseMockModels, allowSimulated);
        var result = discovery.DiscoverDetailed(directories);

        DiscoveredModels.Clear();
        foreach (var model in result.Models)
        {
            DiscoveredModels.Add(model);
        }

        // Re-select the exactly matching configured model so discovery never
        // silently discards the saved selection.
        RestoreSelectionFromSettings();

        // Report the configured selection alongside the discovery result: an
        // unavailable configured path stays visible as a persistent warning
        // while the path itself is retained unchanged.
        var selectionLine = string.IsNullOrWhiteSpace(_services.Settings.SelectedModelPath)
            ? string.Empty
            : Environment.NewLine + BuildSelectionStatusText();
        SelectionStatusText = BuildDiscoveryStatus(result) + selectionLine;
    }

    /// <summary>
    /// Selects the discovered model whose path is exactly the configured
    /// <see cref="InferenceServerSettings.SelectedModelPath"/>. The configured
    /// path is never replaced by a similar or substitute model: when no exact
    /// match exists the list selection is cleared while the configured path
    /// itself is retained and reported as unavailable.
    /// </summary>
    private void RestoreSelectionFromSettings()
    {
        var configured = _services.Settings.SelectedModelPath;
        SelectedModel = string.IsNullOrWhiteSpace(configured)
            ? null
            : DiscoveredModels.FirstOrDefault(model => string.Equals(model.FilePath, configured, StringComparison.Ordinal));
    }

    private static string BuildDiscoveryStatus(ModelDiscoveryResult result)
    {
        var status = result.Models.Count == 0
            ? "No GGUF model files found in the configured model search directories."
            : $"{result.Models.Count} model file(s) found.";

        if (result.InaccessibleDirectories.Count > 0)
        {
            status += " Skipped inaccessible or missing directories: "
                + string.Join(", ", result.InaccessibleDirectories) + ".";
        }

        return status;
    }

    [RelayCommand]
    private void UseSelectedModel()
    {
        if (SelectedModel is null)
        {
            SelectionStatusText = "Select a model first.";
            return;
        }

        _services.Settings.SelectedModelPath = SelectedModel.FilePath;
        UpdateSelectionStatus();
    }

    private void UpdateSelectionStatus() => SelectionStatusText = BuildSelectionStatusText();

    /// <summary>
    /// Builds the selection status line. When the configured model file cannot
    /// be found the path is reported as unavailable — the configured path is
    /// retained unchanged and no substitute model is ever offered.
    /// </summary>
    private string BuildSelectionStatusText()
    {
        var configured = _services.Settings.SelectedModelPath?.Trim();
        if (string.IsNullOrEmpty(configured))
        {
            return "No model selected.";
        }

        return File.Exists(configured)
            ? "Selected model: " + configured
            : "Selected model: " + configured + Environment.NewLine
                + "Warning: the configured model file is unavailable; the path is retained unchanged and no other model is substituted.";
    }
}