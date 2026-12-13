using System.Diagnostics;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;
using Xunit;

namespace InferenceManager.Tests;

public sealed class LinuxProcessRunnerTests : IDisposable
{
    private readonly List<string> _temporaryFiles = new();

    public void Dispose()
    {
        foreach (var file in _temporaryFiles)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Best effort cleanup.
            }
        }
    }

    [Fact]
    public void BuildStartInfo_passes_arguments_as_a_structured_list()
    {
        var startInfo = LinuxProcessRunner.BuildStartInfo(
            "/opt/llama/llama-server",
            new[] { "-m", "model.gguf", "--port", "8080", "--alias \"bad;name\"" },
            new Dictionary<string, string?>());

        Assert.False(startInfo.UseShellExecute);
        Assert.Equal("/opt/llama/llama-server", startInfo.FileName);
        Assert.Equal(new[] { "-m", "model.gguf", "--port", "8080", "--alias \"bad;name\"" }, startInfo.ArgumentList.ToArray());

        // No shell is ever involved, even for arguments containing shell metacharacters.
        Assert.Contains("--alias \"bad;name\"", startInfo.ArgumentList);
    }

    [Fact]
    public void BuildStartInfo_merges_environment_variables()
    {
        var startInfo = LinuxProcessRunner.BuildStartInfo(
            "/opt/llama/llama-server",
            Array.Empty<string>(),
            new Dictionary<string, string?>
            {
                ["CUDA_VISIBLE_DEVICES"] = "0",
                ["REMOVED_VARIABLE"] = null,
            });

        Assert.Equal("0", startInfo.EnvironmentVariables["CUDA_VISIBLE_DEVICES"]);
        Assert.False(startInfo.EnvironmentVariables.ContainsKey("REMOVED_VARIABLE"));
    }

    [Fact]
    public void BuildStartInfo_appends_ld_library_path_to_the_inherited_value()
    {
        var inherited = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
        Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", "/inherited/lib");
        try
        {
            var startInfo = LinuxProcessRunner.BuildStartInfo(
                "/opt/llama/llama-server",
                Array.Empty<string>(),
                new Dictionary<string, string?> { ["LD_LIBRARY_PATH"] = "/new/lib" });

            Assert.Equal(
                "/new/lib" + Path.PathSeparator + "/inherited/lib",
                startInfo.EnvironmentVariables["LD_LIBRARY_PATH"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", inherited);
        }
    }

    [Fact]
    public void Start_throws_platform_not_supported_off_linux()
    {
        if (OperatingSystem.IsLinux())
        {
            return;
        }

        var runner = new LinuxProcessRunner();
        Assert.False(runner.IsSimulated);
        Assert.Throws<PlatformNotSupportedException>(() => runner.Start(
            "/opt/llama/llama-server",
            Array.Empty<string>(),
            new Dictionary<string, string?>(),
            CancellationToken.None));
    }

    [Fact]
    public void ReadCommandLine_splits_nul_separated_arguments()
    {
        var directory = CreateTempFile("cmdline", Join(new[] { "llama-server", "-m", "model.gguf" }));

        var argv = LinuxExternalProcessScanner.ReadCommandLine(directory);

        Assert.Equal(new[] { "llama-server", "-m", "model.gguf" }, argv);
    }

    [Fact]
    public void ReadCommandLine_returns_empty_for_missing_or_unreadable_files()
    {
        Assert.Empty(LinuxExternalProcessScanner.ReadCommandLine("/proc/999999999-does-not-exist"));
    }

    [Theory]
    [InlineData(new[] { "/usr/local/bin/llama-server", "--port", "8080" }, true)]
    [InlineData(new[] { "llama-server" }, true)]
    [InlineData(new[] { "/opt/llama/LLAMA-SERVER" }, true)]
    [InlineData(new[] { "/usr/bin/python3", "serve.py" }, false)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--port", "8080" }, false)]
    public void IsCompatibleCommand_detects_known_server_executables(string[] argv, bool expected)
    {
        Assert.Equal(
            expected,
            LinuxExternalProcessScanner.IsCompatibleCommand(argv));
    }

    private static string Join(string[] parts) => string.Join('\0', parts);

    private string CreateTempFile(string fileName, string content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "inference-manager-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        var file = Path.Combine(directory, fileName);
        File.WriteAllText(file, content);
        _temporaryFiles.Add(file);
        return directory;
    }
}