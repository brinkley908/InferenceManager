using System.Diagnostics;

namespace InferenceManager.Infrastructure.Hardware;

/// <summary>
/// Runs short-lived external command-line tools (currently only nvidia-smi)
/// and captures their standard output. Any failure — missing executable,
/// non-zero exit code, timeout — collapses to null so callers can degrade to
/// "metric unavailable" instead of surfacing fabricated values.
/// </summary>
internal static class CommandExecutor
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static string? Run(string fileName, IReadOnlyList<string> arguments, TimeSpan? timeout = null)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return null;
            }

            // Drain both streams concurrently to avoid pipe deadlocks.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            var completed = process.WaitForExit((int)(timeout ?? DefaultTimeout).TotalMilliseconds);
            if (!completed)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Best effort; the process may already be gone.
                }

                return null;
            }

            stdoutTask.GetAwaiter().GetResult();
            stderrTask.GetAwaiter().GetResult();

            return process.ExitCode == 0 ? stdoutTask.Result : null;
        }
        catch
        {
            // Missing executable, permission denied, etc.
            return null;
        }
    }
}