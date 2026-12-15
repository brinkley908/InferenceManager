namespace InferenceManager.Core;

/// <summary>
/// Result of pre-launch validation. Never contains secrets. Issues block the
/// launch; warnings are informational (for example an unverifiable model
/// capability that needs live confirmation) and never block it.
/// </summary>
public sealed record LaunchValidationResult(
    bool IsValid,
    IReadOnlyList<string> Issues,
    IReadOnlyList<string>? Warnings = null);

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
    private readonly VisionCapabilityEvaluator _visionEvaluator;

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
        bool simulatedOperation = false,
        VisionCapabilityEvaluator? visionEvaluator = null)
    {
        _portChecker = portChecker ?? TcpPortAvailabilityChecker.Instance;
        _fileExists = fileExists ?? File.Exists;
        _checkPortAvailability = checkPortAvailability;
        _simulatedOperation = simulatedOperation;
        _visionEvaluator = visionEvaluator ?? new VisionCapabilityEvaluator(fileExists: _fileExists);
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

        var warnings = new List<string>();
        if (settings.EnableVision)
        {
            // settings.Validate() already reports a missing projector selection.
            if (!string.IsNullOrWhiteSpace(settings.SelectedProjectorPath)
                && !_fileExists(settings.SelectedProjectorPath!))
            {
                issues.Add($"Multimodal projector file not found: {settings.SelectedProjectorPath}");
            }

            var vision = _visionEvaluator.Assess(
                settings.SelectedModelPath,
                settings.LlamaServerPath,
                settings.SelectedProjectorPath);

            if (vision.State == VisionCapabilityState.BackendUnsupported)
            {
                issues.Add(
                    "Vision is enabled but the configured backend does not provide vision support. Disable vision or select a llama.cpp backend.");
            }

            if (vision.ProjectorCompatibility == ProjectorCompatibility.Incompatible)
            {
                issues.Add(
                    "The selected multimodal projector is incompatible with the selected model"
                    + (vision.CompatibilityEvidence is null ? "." : " (" + vision.CompatibilityEvidence + ")."));
            }
            else if (vision.ProjectorCompatibility == ProjectorCompatibility.Unverified)
            {
                // An unverified projector must never be launched with: select a
                // projector whose compatibility is established, or disable vision.
                issues.Add(
                    "Projector compatibility with the selected model could not be established from available evidence. Select a projector confirmed to belong to this model, or leave vision disabled.");
            }

            if (vision.ModelCapability == ModelVisionCapability.Unknown)
            {
                warnings.Add(
                    "Model vision capability is not verified from metadata. Vision behaviour for this model requires live verification.");
            }
        }

        return new LaunchValidationResult(issues.Count == 0, issues, warnings.Count > 0 ? warnings : null);
    }
}