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
    /// Builds the llama-server argument list. The API key, when configured,
    /// is replaced with <see cref="RedactedSecret"/> so previews and logs can
    /// never leak the secret.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(InferenceServerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var arguments = new List<string>();

        if (!string.IsNullOrWhiteSpace(settings.SelectedModelPath))
        {
            arguments.Add("--model");
            arguments.Add(settings.SelectedModelPath);
        }

        if (settings.GpuDevices.Count > 0)
        {
            arguments.Add("--device");
            arguments.Add(string.Join(",", settings.GpuDevices));
        }

        if (!string.IsNullOrWhiteSpace(settings.SplitMode))
        {
            arguments.Add("--split-mode");
            arguments.Add(settings.SplitMode!.Trim());
        }

        if (settings.ContextSize > 0)
        {
            arguments.Add("--ctx-size");
            arguments.Add(settings.ContextSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (settings.ParallelSlots > 0)
        {
            arguments.Add("--parallel");
            arguments.Add(settings.ParallelSlots.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (settings.KvUnified)
        {
            arguments.Add("--kv-unified");

            if (settings.KvUnifiedPerSlotContext is > 0)
            {
                arguments.Add("--kv-unified-per-slot");
                arguments.Add(settings.KvUnifiedPerSlotContext.Value
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        if (settings.AutoFit)
        {
            arguments.Add("--fit");
            arguments.Add("on");
        }

        if (settings.FlashAttention)
        {
            arguments.Add("--flash-attn");
            arguments.Add("on");
        }

        if (!string.IsNullOrWhiteSpace(settings.KCacheQuantization))
        {
            arguments.Add("--cache-type-k");
            arguments.Add(settings.KCacheQuantization!.Trim());
        }

        if (!string.IsNullOrWhiteSpace(settings.VCacheQuantization))
        {
            arguments.Add("--cache-type-v");
            arguments.Add(settings.VCacheQuantization!.Trim());
        }

        arguments.Add("--host");
        arguments.Add(settings.ApiHost.Trim());

        arguments.Add("--port");
        arguments.Add(settings.ApiPort.ToString(System.Globalization.CultureInfo.InvariantCulture));

        if (!string.IsNullOrEmpty(settings.ApiKey))
        {
            arguments.Add("--api-key");
            arguments.Add(RedactedSecret);
        }

        return arguments;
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

        foreach (var argument in BuildArguments(settings))
        {
            lines.Add("    " + QuoteIfNecessary(argument) + " \\");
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