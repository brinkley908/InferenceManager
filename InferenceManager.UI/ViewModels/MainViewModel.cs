using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace InferenceManager.UI.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public ObservableCollection<NavigationItemViewModel> Sections { get; } = new();

    [ObservableProperty]
    private NavigationItemViewModel? _selectedSection;

    [ObservableProperty]
    private object? _currentSection;

    /// <summary>
    /// Coordinates graceful application shutdown: confirms intent, stops the
    /// managed inference server and releases lifecycle resources before exit.
    /// </summary>
    public ApplicationShutdownCoordinator Shutdown { get; }

    /// <summary>
    /// Build identification shown at the bottom of the navigation sidebar on
    /// every page as one line per piece of identification: the semantic
    /// application version, the complete build identifier (with the explicit
    /// development-build fallback) and the short Git SHA with its
    /// modified/dirty indicator where applicable.
    /// </summary>
    public string VersionText { get; } = BuildInfo.VersionText;
    public string BuildText { get; } = BuildInfo.BuildText;
    public string CommitText { get; } = BuildInfo.CommitText ?? string.Empty;
    public bool HasCommitText { get; } = BuildInfo.CommitText is not null;

    public MainViewModel()
        : this(new AppServices())
    {
    }

    public MainViewModel(AppServices services)
    {
        Shutdown = new ApplicationShutdownCoordinator(services.ServerController, services);
        Sections.Add(new NavigationItemViewModel("Dashboard", "\u25CE", new DashboardViewModel(services.ServerController, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action), services.HardwareMonitor, services.Settings, services.InferenceTelemetry, services.ActivityMonitor)));
        Sections.Add(new NavigationItemViewModel("Models", "\u25A4", new ModelsViewModel(services)));
        Sections.Add(new NavigationItemViewModel("Configuration", "\u2699", new ConfigurationViewModel(services)));
        Sections.Add(new NavigationItemViewModel("Profiles", "\u274F", new ProfilesViewModel(services)));
        Sections.Add(new NavigationItemViewModel("Monitoring", "\u25D4", new MonitoringViewModel(services.HardwareMonitor, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action), services.InferenceTelemetry, services.Settings.Monitoring, services.ActivityMonitor)));
        Sections.Add(new NavigationItemViewModel("Logs and Diagnostics", "\u2261", new LogsViewModel(services.ServerController, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action), services.Settings.Monitoring)));
        SelectedSection = Sections[0];
    }

    partial void OnSelectedSectionChanged(NavigationItemViewModel? value)
    {
        CurrentSection = value?.ViewModel;
    }
}
