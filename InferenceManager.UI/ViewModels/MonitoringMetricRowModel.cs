using System;
using System.Collections.Generic;
using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>Human-readable names for the monitoring metrics and modes.</summary>
public static class MonitoringMetricNames
{
    public static string Name(MonitoringMetric metric) => metric switch
    {
        MonitoringMetric.CpuUtilization => "CPU utilisation",
        MonitoringMetric.SystemMemory => "System memory",
        MonitoringMetric.GpuUtilization => "GPU utilisation",
        MonitoringMetric.GpuMemory => "GPU memory",
        MonitoringMetric.GpuTemperature => "GPU temperature",
        MonitoringMetric.GpuPower => "GPU power",
        MonitoringMetric.GpuFan => "GPU fan speed",
        MonitoringMetric.GenerationThroughput => "Generation throughput",
        MonitoringMetric.PromptProcessingThroughput => "Prompt processing throughput",
        MonitoringMetric.ContextUtilization => "Context utilisation",
        MonitoringMetric.SlotActivity => "Inference slot activity",
        MonitoringMetric.PrefixCache => "Prefix cache statistics",
        MonitoringMetric.Truncation => "Context truncation statistics",
        _ => metric.ToString(),
    };

    public static string Name(MonitoringMode mode) => mode switch
    {
        MonitoringMode.Standard => "Standard — current monitoring behaviour",
        MonitoringMode.Performance => "Performance — nonessential monitoring disabled",
        MonitoringMode.Minimal => "Minimal — all optional monitoring suspended",
        MonitoringMode.Custom => "Custom — individual configuration",
        _ => mode.ToString(),
    };
}

/// <summary>
/// One editable row of the monitoring settings: a metric name, a visibility
/// state (displayed / hidden / disabled) and, for hardware sensors, an
/// "unreliable" flag. Reads and writes go straight to the shared
/// <see cref="MonitoringSettings"/>, so changes take effect immediately.
/// </summary>
public sealed class MonitoringMetricRowModel
{
    private readonly Func<MonitoringMetricState> _getState;
    private readonly Action<MonitoringMetricState> _setState;
    private readonly Func<bool> _getUnreliable;
    private readonly Action<bool> _setUnreliable;

    public MonitoringMetricRowModel(
        string displayName,
        bool showUnreliable,
        Func<MonitoringMetricState> getState,
        Action<MonitoringMetricState> setState,
        Func<bool> getUnreliable,
        Action<bool> setUnreliable)
    {
        DisplayName = displayName;
        ShowUnreliable = showUnreliable;
        _getState = getState;
        _setState = setState;
        _getUnreliable = getUnreliable;
        _setUnreliable = setUnreliable;
    }

    public string DisplayName { get; }

    /// <summary>Hardware sensors can be marked unreliable; telemetry metrics cannot.</summary>
    public bool ShowUnreliable { get; }

    public IReadOnlyList<MonitoringMetricState> AvailableStates { get; } = new[]
    {
        MonitoringMetricState.Displayed,
        MonitoringMetricState.Hidden,
        MonitoringMetricState.Disabled,
    };

    public MonitoringMetricState State
    {
        get => _getState();
        set => _setState(value);
    }

    public bool Unreliable
    {
        get => _getUnreliable();
        set => _setUnreliable(value);
    }
}