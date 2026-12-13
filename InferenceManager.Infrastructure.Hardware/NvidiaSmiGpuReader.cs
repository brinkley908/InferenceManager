using InferenceManager.Core;

namespace InferenceManager.Infrastructure.Hardware;

/// <summary>
/// Reads NVIDIA GPU inventory and live metrics through the nvidia-smi command
/// line tool, which is present on both Linux and Windows whenever a working
/// NVIDIA driver is installed. All parsing goes through <see cref="HardwareParsers"/>
/// so the interpretation of the output is shared and unit tested; this class
/// only performs I/O.
/// </summary>
public sealed class NvidiaSmiGpuReader : IGpuMetricsReader
{
    private const string Executable = "nvidia-smi";

    private static readonly IReadOnlyList<string> InventoryArguments = BuildArguments(HardwareParsers.NvidiaSmiQueries.Inventory);
    private static readonly IReadOnlyList<string> MetricsArguments = BuildArguments(HardwareParsers.NvidiaSmiQueries.Metrics);
    private static readonly IReadOnlyList<string> DriverArguments = BuildArguments(HardwareParsers.NvidiaSmiQueries.DriverVersion);

    /// <summary>Live per-GPU metrics; an empty list when nvidia-smi is unavailable.</summary>
    public Task<IReadOnlyList<GpuLiveSample>> ReadGpuSamplesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var csv = CommandExecutor.Run(Executable, MetricsArguments);
        return Task.FromResult(HardwareParsers.ParseGpuSamples(csv));
    }

    /// <summary>Inventory (index, name, PCI bus id, memory) from nvidia-smi.</summary>
    public IReadOnlyList<GpuInventoryInfo> ReadInventory() =>
        HardwareParsers.ParseGpuInventory(CommandExecutor.Run(Executable, InventoryArguments));

    /// <summary>User-space driver version string, or null when unavailable.</summary>
    public string? ReadDriverVersion() =>
        HardwareParsers.ParseDriverVersion(CommandExecutor.Run(Executable, DriverArguments));

    private static IReadOnlyList<string> BuildArguments(string query) => new[]
    {
        "--query-gpu=" + query,
        "--format=csv,noheader,nounits",
    };
}