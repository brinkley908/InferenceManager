using System.Collections.ObjectModel;
using System.ComponentModel;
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
        _useMockModels = _services.Settings.UseMockModels;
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
            UpdateSelectionStatus();
        }
    }

    public ObservableCollection<GGUFModelInfo> DiscoveredModels { get; } = new();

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
        _services.Settings.UseMockModels = UseMockModels;

        IGGUFModelDiscovery discovery = UseMockModels
            ? new MockGGUFModelDiscovery()
            : new FileSystemGGUFModelDiscovery();

        DiscoveredModels.Clear();
        foreach (var model in discovery.Discover(directories))
        {
            DiscoveredModels.Add(model);
        }

        SelectionStatusText = DiscoveredModels.Count == 0
            ? "No GGUF model files found in the configured directories."
            : $"{DiscoveredModels.Count} model file(s) found.";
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

    private void UpdateSelectionStatus() =>
        SelectionStatusText = string.IsNullOrWhiteSpace(_services.Settings.SelectedModelPath)
            ? "No model selected."
            : "Selected model: " + _services.Settings.SelectedModelPath;
}