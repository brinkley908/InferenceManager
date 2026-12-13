using InferenceManager.Core;

namespace InferenceManager.Infrastructure.Linux;

/// <summary>
/// Discovers externally launched inference server processes by inspecting
/// /proc/&lt;pid&gt;/cmdline. Detected processes are reported only; they are
/// never started, adopted, signalled or terminated by this application.
/// </summary>
public sealed class LinuxExternalProcessScanner : IExternalInferenceProcessScanner
{
    private static readonly string[] CompatibleExecutableNames =
    {
        "llama-server",
        "llama-cli",
        "llama-main",
    };

    public IReadOnlyList<ExternalInferenceProcessInfo> ScanRunningInferenceProcesses()
    {
        var results = new List<ExternalInferenceProcessInfo>();
        if (!OperatingSystem.IsLinux())
        {
            return results;
        }

        string[] procEntries;
        try
        {
            procEntries = System.IO.Directory.GetDirectories("/proc");
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            return results;
        }

        foreach (var entry in procEntries)
        {
            var name = System.IO.Path.GetFileName(entry);
            if (!int.TryParse(name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid))
            {
                continue;
            }

            if (pid == Environment.ProcessId)
            {
                continue;
            }

            var argv = ReadCommandLine(entry);
            if (argv.Count == 0)
            {
                continue;
            }

            if (IsCompatibleCommand(argv))
            {
                var executableName = System.IO.Path.GetFileName(argv[0]);
                results.Add(new ExternalInferenceProcessInfo(pid, executableName, string.Join(' ', argv)));
            }
        }

        return results;
    }

    internal static IReadOnlyList<string> ReadCommandLine(string procDirectory)
    {
        try
        {
            var raw = System.IO.File.ReadAllText(System.IO.Path.Combine(procDirectory, "cmdline"));
            return raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Determines whether an argv vector names a known inference server. The
    /// first non-option token is treated as the executable path and compared
    /// against the known server names, case-insensitively.
    /// </summary>
    public static bool IsCompatibleCommand(IReadOnlyList<string> argv)
    {
        foreach (var token in argv)
        {
            if (token.Length == 0)
            {
                continue;
            }

            if (token[0] == '-')
            {
                continue;
            }

            var executableName = System.IO.Path.GetFileName(token);
            return Array.Exists(CompatibleExecutableNames, name => string.Equals(name, executableName, StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }
}