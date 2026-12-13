namespace InferenceManager.Core;

/// <summary>Result of pre-launch validation. Never contains secrets.</summary>
public sealed record LaunchValidationResult(bool IsValid, IReadOnlyList<string> Issues);

/// <summary>
/// Validates an inference configuration before launch: settings sanity,
/// backend executable and model file availability, and API port occupancy.
/// The file-existence and port checks are injectable so tests and simulated
/// (Windows development) mode can control them.
/// </summary>
public sealed class PreLaunchValidator
{
    private readonly IPortAvailabilityChecker _portChecker;
    private readonly Func<string, bool> _fileExists;
    private readonly bool _checkPortAvailability;
    private readonly bool _simulatedOperation;

    /// <param name="portChecker">Port occupancy checker; required when port checking is enabled.</param>
    /// <param name="fileExists">
    /// File existence probe. Defaults to <see cref="File.Exists"/>. Simulated
    /// mode passes a probe that always reports availability.
    /// </param>
    /// <param name="checkPortAvailability">
    /// Disable for simulated operation, where a non-local API host would
    /// otherwise produce misleading port-occupancy results.
    /// </param>
    /// <param name="simulatedOperation">
    /// Enables simulated-mode relaxation: the backend executable, GGUF model
    /// file and API port occupancy are not required, because no real process
    /// is ever launched. Basic settings sanity is still validated. This never
    /// applies to real operation.
    /// </param>
    public PreLaunchValidator(
        IPortAvailabilityChecker? portChecker = null,
        Func<string, bool>? fileExists = null,
        bool checkPortAvailability = true,
        bool simulatedOperation = false)
    {
        _portChecker = portChecker ?? TcpPortAvailabilityChecker.Instance;
        _fileExists = fileExists ?? File.Exists;
        _checkPortAvailability = checkPortAvailability;
        _simulatedOperation = simulatedOperation;
    }

    public LaunchValidationResult Validate(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var issues = settings.Validate().ToList();

        if (_simulatedOperation)
        {
            // Simulated mode intentionally never launches a real process, so
            // requiring a real backend executable, model file or free port
            // would block simulated Start/Stop/Restart. Relaxed only here.
            return new LaunchValidationResult(issues.Count == 0, issues);
        }

        if (string.IsNullOrWhiteSpace(settings.LlamaServerPath))
        {
            issues.Add("Backend executable is not configured. Set the llama-server path on the Configuration page.");
        }
        else if (!_fileExists(settings.LlamaServerPath!))
        {
            issues.Add($"Backend executable not found: {settings.LlamaServerPath}");
        }

        if (string.IsNullOrWhiteSpace(settings.SelectedModelPath))
        {
            issues.Add("No model file selected. Discover or select a GGUF model first.");
        }
        else if (!_fileExists(settings.SelectedModelPath!))
        {
            issues.Add($"Model file not found: {settings.SelectedModelPath}");
        }

        if (_checkPortAvailability && !_portChecker.IsPortAvailable(settings.ApiHost, settings.ApiPort))
        {
            issues.Add(
                $"API port {settings.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture)} is already in use.");
        }

        return new LaunchValidationResult(issues.Count == 0, issues);
    }
}