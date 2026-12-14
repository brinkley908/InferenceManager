using System;
using System.Collections.ObjectModel;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// Displays inference server output captured from the managed process. All
/// lines have already passed through secret redaction in Core before being
/// raised, so API keys never reach this view.
/// </summary>
public sealed class LogsViewModel : ViewModelBase
{
    private readonly InferenceServerController? _controller;
    private readonly Action<Action> _uiPost;
    private readonly MonitoringSettings? _monitoringSettings;

    /// <summary>Captured server output lines, oldest first.</summary>
    public ObservableCollection<ServerLogLine> Lines { get; } = new();

    public LogsViewModel()
    {
        _uiPost = static action => Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }

    public LogsViewModel(InferenceServerController controller)
        : this(controller, static action => Avalonia.Threading.Dispatcher.UIThread.Post(action))
    {
    }

    /// <summary>
    /// Creates the logs view-model for a controller using an injectable
    /// UI-thread dispatcher so capture can be tested without a GUI.
    /// </summary>
    public LogsViewModel(InferenceServerController controller, Action<Action> uiPost, MonitoringSettings? monitoringSettings = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _uiPost = uiPost ?? throw new ArgumentNullException(nameof(uiPost));
        _monitoringSettings = monitoringSettings;
        _controller.LogLineReceived += OnLogLineReceived;
    }

    public bool HasController => _controller is not null;

    public bool IsSimulated => _controller?.IsSimulated == true;

    public bool IsLive => !IsSimulated;

    /// <summary>Plain-language banner text explaining the current mode.</summary>
    public string ModeText =>
        _controller is null
            ? "No server controller is available on this platform."
            : _controller.IsSimulated
                ? "SIMULATED operation — output below is generated locally and does not reflect a real llama-server process or hardware."
                : "Live — output below comes from the managed llama-server process.";

    private void OnLogLineReceived(ServerLogLine line)
    {
        // Live viewer updates are optional; when disabled, no lines are stored
        // or rendered. Controller-level supervision (state changes, error
        // classification and stream draining) is completely unaffected.
        if (_monitoringSettings is not null && !_monitoringSettings.EnableLiveLogViewer)
        {
            return;
        }

        _uiPost(() => Lines.Add(line));
    }
}