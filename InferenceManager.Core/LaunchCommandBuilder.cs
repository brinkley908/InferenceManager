using System.Text;

namespace InferenceManager.Core;

/// <summary>
/// Generates the standalone llama-server launch command from
/// <see cref="InferenceServerSettings"/>. The generated preview follows the
/// working baseline documented in section 10 of SPECIFICATION.md and always
/// redacts API credentials.
/// </summary>
public static class LaunchCommandBuilder
{
    /// <summary>Replacement shown for the API key in generated previews.</summary>
    public const string RedactedSecret = "********";

    /// <summary>
    /// Builds the authoritative llama-server argument list used to launch the
    /// real process. The configured API key is passed through verbatim (as a
    /// single structured argument — never shell-quoted) because the backend
    /// must receive the actual credential. Redaction applies only to previews,
    /// logs and diagnostics.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(InferenceServerSettings settings)
    {
        var arguments = new List<string>();

        foreach (var (option, value) in BuildArgumentPairs(settings, redactApiKey: false))
        {
            arguments.Add(option);
            if (value is not null)
            {
                arguments.Add(value);
            }
        }

        return arguments;
    }

    /// <summary>
    /// Builds the ordered (option, value) pairs that describe the launch
    /// arguments. A null value marks a value-less flag. When <paramref name="redactApiKey"/> is
    /// true the API key is replaced with <see cref="RedactedSecret"/>; previews pass
    /// true, the real process launch passes false.
    /// </summary>
    private static List<(string Option, string? Value)> BuildArgumentPairs(InferenceServerSettings settings, bool redactApiKey)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var pairs = new List<(string, string?)>();

        if (!string.IsNullOrWhiteSpace(settings.SelectedModelPath))
        {
            pairs.Add(("--model", settings.SelectedModelPath));
        }

        // Vision control arguments. The installed LM Studio bundled backend was
        // verified via --help to support --mmproj FILE, --mmproj-auto,
        // --no-mmproj and the related flags, with automatic projector use
        // enabled by default. Other backend builds are not assumed to accept
        // these arguments and therefore receive none.
        if (settings.EnableVision)
        {
            if (!string.IsNullOrWhiteSpace(settings.SelectedProjectorPath))
            {
                pairs.Add(("--mmproj", settings.SelectedProjectorPath));
            }
        }
        else if (BackendCapabilityProbe.SupportsProjectorArguments(settings.LlamaServerPath))
        {
            // Vision is disabled: always explicitly suppress the backend's
            // automatic projector discovery, regardless of any adjacent
            // projector file, so no inherited environment or adjacent file can
            // unintentionally enable projector loading. Exactly one projector
            // argument is ever supplied.
            pairs.Add(("--no-mmproj", null));
        }

        if (settings.GpuDevices.Count > 0)
        {
            pairs.Add(("--device", string.Join(",", settings.GpuDevices)));
        }

        if (!string.IsNullOrWhiteSpace(settings.SplitMode))
        {
            pairs.Add(("--split-mode", settings.SplitMode!.Trim()));
        }

        // Explicit GPU offload and generation thread controls. Both are emitted
        // only when the user sets a value: omission preserves the backend's
        // automatic behaviour (verified installed defaults: --gpu-layers auto,
        // --threads -1). No --threads-batch argument is ever generated.
        if (settings.GpuOffloadLayers is { } gpuOffloadLayers && gpuOffloadLayers >= 0)
        {
            pairs.Add(("--gpu-layers", gpuOffloadLayers.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (settings.CpuThreads is { } cpuThreads && cpuThreads > 0)
        {
            pairs.Add(("--threads", cpuThreads.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (settings.ContextSize > 0)
        {
            pairs.Add(("--ctx-size", settings.ContextSize.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (settings.ParallelSlots > 0)
        {
            pairs.Add(("--parallel", settings.ParallelSlots.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        if (settings.KvUnified)
        {
            pairs.Add(("--kv-unified", null));

            if (settings.KvUnifiedPerSlotContext is > 0)
            {
                pairs.Add(("--kv-unified-per-slot", settings.KvUnifiedPerSlotContext.Value
                    .ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }

        if (settings.AutoFit)
        {
            pairs.Add(("--fit", "on"));
        }

        if (settings.FlashAttention)
        {
            pairs.Add(("--flash-attn", "on"));
        }

        if (!string.IsNullOrWhiteSpace(settings.KCacheQuantization))
        {
            pairs.Add(("--cache-type-k", settings.KCacheQuantization!.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(settings.VCacheQuantization))
        {
            pairs.Add(("--cache-type-v", settings.VCacheQuantization!.Trim()));
        }

        pairs.Add(("--host", settings.ApiHost.Trim()));
        pairs.Add(("--port", settings.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        if (!string.IsNullOrEmpty(settings.ApiKey))
        {
            pairs.Add(("--api-key", redactApiKey ? RedactedSecret : settings.ApiKey));
        }

        return pairs;
    }

    /// <summary>
    /// Builds a readable, shell-style preview of the standalone launch
    /// command, mirroring section 10 of SPECIFICATION.md. Secrets are redacted.
    /// </summary>
    public static string BuildPreview(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var lines = new List<string>();

        var libraryPath = string.Join(":", settings.BackendLibraryDirectories
            .Where(directory => !string.IsNullOrWhiteSpace(directory)));

        if (libraryPath.Length > 0)
        {
            lines.Add(@"env LD_LIBRARY_PATH=""" + libraryPath + @""" \");
        }

        var executable = string.IsNullOrWhiteSpace(settings.LlamaServerPath)
            ? InferenceServerSettings.UnsetExecutablePlaceholder
            : settings.LlamaServerPath;

        lines.Add("    " + QuoteIfNecessary(executable) + " \\");

        // Each option and its associated value share one line where practical.
        foreach (var (option, value) in BuildArgumentPairs(settings, redactApiKey: true))
        {
            lines.Add(value is null
                ? "    " + option + " \\"
                : "    " + option + " " + QuoteIfNecessary(value) + " \\");
        }

        if (lines.Count > 0)
        {
            // Remove the trailing continuation from the final line.
            lines[lines.Count - 1] = lines[lines.Count - 1].TrimEnd(' ');
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Builds the OpenAI-compatible base URL for the configured endpoint.</summary>
    public static string BuildEndpoint(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return $"http://{ResolveHost(settings)}:{settings.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture)}/v1";
    }

    /// <summary>Builds the health-check URL used for API readiness detection.</summary>
    public static string BuildHealthEndpoint(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return $"http://{ResolveHost(settings)}:{settings.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture)}/health";
    }

    /// <summary>
    /// Builds environment variable overrides for the launched process, such as
    /// LD_LIBRARY_PATH for backend vendor libraries. Secrets are never included.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> BuildEnvironment(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var libraryPath = string.Join(
            System.IO.Path.PathSeparator.ToString(),
            settings.BackendLibraryDirectories.Where(directory => !string.IsNullOrWhiteSpace(directory)));

        return libraryPath.Length == 0
            ? EmptyEnvironment
            : new Dictionary<string, string?> { ["LD_LIBRARY_PATH"] = libraryPath };
    }

    private static readonly IReadOnlyDictionary<string, string?> EmptyEnvironment =
        new Dictionary<string, string?>();

    private static string ResolveHost(InferenceServerSettings settings) =>
        string.IsNullOrWhiteSpace(settings.ApiHost) ? "127.0.0.1" : settings.ApiHost.Trim();

    private static string QuoteIfNecessary(string value) =>
        value.Contains(' ') || value.Length == 0 ? "\"" + value + "\"" : value;
}