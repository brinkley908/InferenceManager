using System.Diagnostics;
using System.Runtime.InteropServices;
using InferenceManager.Core;

namespace InferenceManager.Infrastructure.Linux;

/// <summary>Minimal POSIX signal support used for graceful shutdown.</summary>
internal static class NativeMethods
{
    public const int SIGINT = 2;
    public const int SIGTERM = 15;
    public const int SIGKILL = 9;

    [DllImport("libc", SetLastError = true)]
    public static extern int kill(int pid, int signal);
}

/// <summary>
/// A managed inference process on Linux. Output is captured through redirected
/// standard streams; shutdown is requested with SIGTERM first, escalating to
/// SIGKILL when the process ignores the graceful request.
/// </summary>
public sealed class LinuxProcess : IInferenceProcess
{
    private readonly Process _process;
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal LinuxProcess(Process process)
    {
        _process = process;
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => CompleteExit(SafeExitCode());
    }

    public bool HasExited => _exit.Task.IsCompleted;

    public int? ExitCode => HasExited ? _exit.Task.Result : null;

    public event EventHandler<int>? Exited;

    public async Task PumpOutputAsync(
        Func<ServerLogStream, string, Task> onLine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onLine);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var stdout = ReadLoopAsync(_process.StandardOutput, ServerLogStream.StandardOutput, onLine, linked.Token);
        var stderr = ReadLoopAsync(_process.StandardError, ServerLogStream.StandardError, onLine, linked.Token);

        try
        {
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancellation simply ends output streaming.
        }
    }

    private static async Task ReadLoopAsync(
        StreamReader reader,
        ServerLogStream stream,
        Func<ServerLogStream, string, Task> onLine,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or ObjectDisposedException)
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                await onLine(stream, line).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation simply ends output streaming.
        }
    }

    public async Task<int?> StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var exitTask = _exit.Task;
        if (exitTask.IsCompleted)
        {
            return SafeExitCode();
        }

        SendSignal(NativeMethods.SIGTERM);

        if (await WaitAsync(exitTask, gracePeriod).ConfigureAwait(false))
        {
            return SafeExitCode();
        }

        SendSignal(NativeMethods.SIGKILL);

        if (await WaitAsync(exitTask, TimeSpan.FromSeconds(5)).ConfigureAwait(false))
        {
            return SafeExitCode();
        }

        return null;
    }

    private static async Task<bool> WaitAsync(Task exitTask, TimeSpan timeout)
    {
        var completed = await Task.WhenAny(exitTask, Task.Delay(timeout)).ConfigureAwait(false);
        return completed == exitTask;
    }

    private void SendSignal(int signal)
    {
        if (_process.HasExited)
        {
            return;
        }

        try
        {
            NativeMethods.kill(_process.Id, signal);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Signal support unavailable; fall back to the managed kill (SIGKILL).
            try
            {
                _process.Kill();
            }
            catch (Exception e2) when (e2 is InvalidOperationException)
            {
                // Process exited between the check and the kill; nothing to do.
            }
        }
    }

    private int SafeExitCode()
    {
        try
        {
            return _process.ExitCode;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return -1;
        }
    }

    private void CompleteExit(int exitCode)
    {
        if (System.Threading.Interlocked.Exchange(ref _exitRaised, 1) != 0)
        {
            return;
        }

        _exit.TrySetResult(exitCode);

        try
        {
            Exited?.Invoke(this, exitCode);
        }
        catch
        {
            // Never let a handler fault the process lifecycle.
        }
    }

    private int _exitRaised;
}

/// <summary>
/// Launches inference server processes on Linux using structured argument
/// lists — never through a shell. Environment variables from the settings are
/// merged into the inherited environment; <c>LD_LIBRARY_PATH</c> entries are
/// appended to (rather than replacing) the inherited value.
/// </summary>
public sealed class LinuxProcessRunner : IProcessRunner
{
    public bool IsSimulated => false;

    public IInferenceProcess Start(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new InvalidOperationException("No backend executable is configured.");
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("LinuxProcessRunner is only supported on Linux.");
        }

        Process process;
        try
        {
            process = Process.Start(BuildStartInfo(executable, arguments, environment))
                ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Failed to start '{executable}': {e.Message}", e);
        }

        return new LinuxProcess(process);
    }

    internal static ProcessStartInfo BuildStartInfo(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> environment)
    {
        var workingDirectory = System.IO.Path.GetDirectoryName(executable);
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
        };

        if (!string.IsNullOrEmpty(workingDirectory) && System.IO.Directory.Exists(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var entry in environment)
        {
            if (entry.Value is null)
            {
                startInfo.EnvironmentVariables.Remove(entry.Key);
                continue;
            }

            if (entry.Key == "LD_LIBRARY_PATH")
            {
                var inherited = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
                startInfo.EnvironmentVariables[entry.Key] =
                    string.IsNullOrEmpty(inherited) ? entry.Value : entry.Value + Path.PathSeparator + inherited;
            }
            else
            {
                startInfo.EnvironmentVariables[entry.Key] = entry.Value;
            }
        }

        return startInfo;
    }
}