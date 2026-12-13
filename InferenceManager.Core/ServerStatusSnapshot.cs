namespace InferenceManager.Core;

/// <summary>
/// Immutable snapshot of the inference server and host status.
/// Null-valued members are measurements or settings that are not currently
/// available; consumers must display them as placeholders, never as real data.
/// This type is independent of any UI framework.
/// </summary>
public sealed record ServerStatusSnapshot
{
    public static readonly ServerStatusSnapshot Empty = new();

    public ServerState State { get; init; } = ServerState.Stopped;

    public string? SelectedModelName { get; init; }

    public string? SelectedBackendName { get; init; }

    public string? ActiveDriverName { get; init; }

    public string? ApiEndpoint { get; init; }

    public double? GpuUtilizationPercent { get; init; }

    public double? GpuMemoryUsedMegabytes { get; init; }

    public double? GpuMemoryTotalMegabytes { get; init; }

    public double? SystemMemoryUsedMegabytes { get; init; }

    public double? SystemMemoryTotalMegabytes { get; init; }

    public double? CpuUtilizationPercent { get; init; }

    public double? GenerationTokensPerSecond { get; init; }

    public double? PromptProcessingTokensPerSecond { get; init; }

    public long? ContextTokensUsed { get; init; }

    public long? ContextTokensCapacity { get; init; }

    public int? ActiveSlots { get; init; }

    public int? TotalSlots { get; init; }
}